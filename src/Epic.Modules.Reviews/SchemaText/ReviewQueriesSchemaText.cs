using Epic.Mcp;
using Epic.Reviews.Contracts;

namespace Epic.Modules.Reviews.SchemaText;

/// <summary>
/// Holds what a model reads for the members of the records in <c>Epic.Reviews.Contracts/ReviewQueries.cs</c>.
/// </summary>
internal static class ReviewQueriesSchemaText
{
    /// <summary>
    /// Gets the text per member.
    /// </summary>
    internal static SchemaDescriptions Descriptions { get; } = new()
    {
        { (ReviewPage<object> value) => value.Items, "The items of this page, newest first." },
        { (ReviewPage<object> value) => value.NextCursor, "Pass this as the cursor of the same collection to read the next page; null when no older items remain." },

        { (ReviewSnapshot value) => value.Findings, "One page of Findings: concerns a person accepted." },
        { (ReviewSnapshot value) => value.Flags, "One page of Flags: concerns raised for a person to accept or dismiss." },

        { (ReviewScope value) => value.RepositoryId, "ID of the registered repository the concern belongs to." },
        { (ReviewScope value) => value.RepositoryName, "Display name of that repository, or null when it is no longer registered." },
        { (ReviewScope value) => value.PullRequest, "The pull request the concern was found in, or null when there is none." },

        { (PullRequestScope value) => value.Number, "Number of the pull request at its provider, or null when it has none." },
        { (PullRequestScope value) => value.Url, "Address of the pull request page, or null when unknown." },
        { (PullRequestScope value) => value.Branch, "Source branch of the pull request as last observed, or null when unknown." },
        { (PullRequestScope value) => value.ObservedAtUtc, "When the provider reported these values, as an ISO 8601 time; null when unknown." },

        { (RevisionSummary value) => value.Id, "ID of the evidence revision." },
        { (RevisionSummary value) => value.RepositoryKey, "Short key of the repository that scopes the revision ID." },
        { (RevisionSummary value) => value.Title, "Short title of the concern." },
        { (RevisionSummary value) => value.Description, "The concern and its consequence." },
        { (RevisionSummary value) => value.Severity, "How severe the concern is." },
        { (RevisionSummary value) => value.Reporter, "Who reported the concern, or null when not supplied." },
        { (RevisionSummary value) => value.Location, "Source location of the first retained excerpt, when supplied." },
        { (RevisionLocation value) => value.Path, "Repository-relative path of the retained source excerpt." },
        { (RevisionLocation value) => value.SourceLines, "Authored line range of the retained excerpt, or null when not supplied." },

        { (FlagAttribution value) => value.Name, "Who raised the Flag." },
        { (FlagAttribution value) => value.RaisedAt, "When the Flag was raised, as an ISO 8601 time." },
        { (FlagAttribution value) => value.FlagDisplayId, "Display ID of the Flag, such as FLG-0001." },

        { (FindingSummary value) => value.Id, "Retained ID of the Finding. Pass it as findingId." },
        { (FindingSummary value) => value.DisplayId, "Display ID people use, such as FND-0001." },
        { (FindingSummary value) => value.Scope, "The repository and pull request the Finding belongs to." },
        { (FindingSummary value) => value.Revision, "Summary of the latest evidence revision." },
        { (FindingSummary value) => value.InitialRevisionId, "ID of the evidence revision the Finding was established with." },
        { (FindingSummary value) => value.SourceFlagId, "ID of the Flag the Finding was accepted from, or null when it was registered directly." },
        { (FindingSummary value) => value.RaisedBy, "Who raised the source Flag and when, or null when there is none." },
        { (FindingSummary value) => value.CreatedAt, "When the Finding was established, as an ISO 8601 time." },
        { (FindingSummary value) => value.UpdatedAt, "When the Finding last changed, as an ISO 8601 time." },
        { (FindingSummary value) => value.HasPostedComment, "True once a comment for the Finding was posted on its pull request." },

        { (FlagReviewSource value) => value.Branch, "Branch that was reviewed, or null when unknown." },
        { (FlagReviewSource value) => value.Commit, "Full Git commit SHA that was reviewed." },
        { (FlagReviewSource value) => value.CommitUrl, "Address of the commit at its provider, or null when Epic could not verify it." },

        { (FlagSummary value) => value.Id, "Retained ID of the Flag. Pass it as flagId." },
        { (FlagSummary value) => value.DisplayId, "Display ID people use, such as FLG-0001." },
        { (FlagSummary value) => value.Scope, "The repository and pull request the Flag belongs to." },
        { (FlagSummary value) => value.Revision, "Summary of the evidence the Flag was raised with." },
        { (FlagSummary value) => value.Status, "Raised while undecided, then Accepted or Dismissed." },
        { (FlagSummary value) => value.RaisedBy, "Who raised the Flag and when." },
        { (FlagSummary value) => value.Decision, "The decision on the Flag, or null while it is undecided." },
        { (FlagSummary value) => value.Source, "The branch and commit that were reviewed, or null for older Flags that did not record them." }
    };
}
