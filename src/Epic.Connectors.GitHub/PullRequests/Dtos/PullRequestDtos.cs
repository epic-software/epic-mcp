using System.Text.Json.Serialization;

namespace Epic.Connectors.GitHub.PullRequests.Dtos;

internal sealed record UserDto(string Login);
internal sealed record RepositoryDto(long Id, UserDto Owner);
internal sealed record GitRefDto(string Ref, string Sha, RepositoryDto? Repo);
internal sealed record TeamDto(string Slug);
internal sealed record PullDto(int Number, string Title, string State, UserDto User, GitRefDto Head, GitRefDto Base,
    [property: JsonPropertyName("html_url")] Uri HtmlUrl,
    [property: JsonPropertyName("created_at")] DateTimeOffset CreatedAt,
    string? Body = null, bool Draft = false,
    [property: JsonPropertyName("closed_at")] DateTimeOffset? ClosedAt = null,
    [property: JsonPropertyName("merged_at")] DateTimeOffset? MergedAt = null,
    [property: JsonPropertyName("mergeable_state")] string? MergeableState = null,
    int? Commits = null,
    [property: JsonPropertyName("changed_files")] int? ChangedFiles = null,
    [property: JsonPropertyName("requested_reviewers")] UserDto[]? RequestedReviewers = null,
    [property: JsonPropertyName("requested_teams")] TeamDto[]? RequestedTeams = null);
internal sealed record CommitAuthorDto(string? Name);
internal sealed record CommitContentDto(CommitAuthorDto? Author, string Message);
internal sealed record CommitDto(string Sha, CommitContentDto Commit);
internal sealed record FileDto(string Filename, string Status, int Additions, int Deletions,
    [property: JsonPropertyName("previous_filename")] string? PreviousFilename = null,
    [property: JsonPropertyName("blob_url")] string? BlobUrl = null, string? Patch = null);
internal sealed record ReviewDto(long Id, UserDto? User, string State,
    [property: JsonPropertyName("submitted_at")] DateTimeOffset? SubmittedAt = null, string? Body = null);
internal sealed record BranchRuleDto(string Type, RuleParametersDto? Parameters = null);
internal sealed record RuleParametersDto(
    [property: JsonPropertyName("required_approving_review_count")] int? RequiredApprovingReviewCount = null,
    [property: JsonPropertyName("required_review_thread_resolution")] bool RequiredReviewThreadResolution = false,
    [property: JsonPropertyName("required_status_checks")] RequiredCheckDto[]? RequiredStatusChecks = null);
internal sealed record RequiredCheckDto(string Context,
    [property: JsonPropertyName("integration_id")] long? IntegrationId = null);
internal sealed record ComparisonDto(CommitDto[] Commits,
    [property: JsonPropertyName("total_commits")] int TotalCommits,
    [property: JsonPropertyName("merge_base_commit")] CommitDto MergeBaseCommit);

internal sealed record PageInfoDto(bool HasNextPage, string? EndCursor);
internal sealed record PageDto<T>(T[] Nodes, PageInfoDto PageInfo);
internal sealed record CountDto(int TotalCount);
internal sealed record ReviewThreadDto(bool IsResolved, CountDto Comments);
internal sealed record ProtectionDto(bool RequiresApprovingReviews, int RequiredApprovingReviewCount,
    bool RequiresStatusChecks, string[] RequiredStatusCheckContexts, bool RequiresConversationResolution = false);
internal sealed record ProtectedRefDto(ProtectionDto? BranchProtectionRule);
internal sealed record AppDto(long DatabaseId);
internal sealed record CheckSuiteDto(AppDto? App);
internal sealed record CheckDto(string? Name = null, string? Context = null, string? Status = null,
    string? Conclusion = null, string? State = null, bool IsRequired = false, CheckSuiteDto? CheckSuite = null);
internal sealed record RollupDto(PageDto<CheckDto> Contexts);
internal sealed record CheckCommitDto(RollupDto? StatusCheckRollup);
internal sealed record CommitNodeDto(CheckCommitDto Commit);
internal sealed record CommitNodesDto(CommitNodeDto[] Nodes);
internal sealed record ReviewPullDto(string HeadRefOid, string BaseRefOid, CountDto Comments,
    string? ReviewDecision, ProtectedRefDto? BaseRef,
    PageDto<ReviewThreadDto>? ReviewThreads = null, CommitNodesDto? Commits = null);
internal sealed record ReviewRepositoryDto(ReviewPullDto? PullRequest);
internal sealed record ReviewDataDto(ReviewRepositoryDto? Repository);
internal sealed record ReviewVariables(string Owner, string Repo, int Number, string? Threads, string? Checks,
    bool ReadThreads, bool ReadChecks);
