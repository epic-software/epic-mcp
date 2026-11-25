using Epic.Connectors.GitHub.PullRequests.Dtos;

namespace Epic.Connectors.GitHub.Issues.Dtos;

// Wire names are snake_case: these records are read and written through GitHubRestJsonContext.
// A repository that does not say whether it takes issues is read as one that does not.
internal sealed record IssueRepositoryDto(long Id, UserDto Owner, bool Private, Uri HtmlUrl,
    bool HasIssues = false, bool Archived = false, string? Visibility = null);
internal sealed record IssueDto(long Id, int Number, Uri HtmlUrl, Uri RepositoryUrl);
internal sealed record IssueBody(string Title, string Body);
