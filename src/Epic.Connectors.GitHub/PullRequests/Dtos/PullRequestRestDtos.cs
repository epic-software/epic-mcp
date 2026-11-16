namespace Epic.Connectors.GitHub.PullRequests.Dtos;

// Wire names are snake_case: these records are read through GitHubRestJsonContext.
internal sealed record UserDto(string Login);
internal sealed record RepositoryDto(long Id, UserDto Owner);
internal sealed record GitRefDto(string Ref, string Sha, RepositoryDto? Repo);
internal sealed record TeamDto(string Slug);
internal sealed record PullDto(int Number, string Title, string State, UserDto User, GitRefDto Head, GitRefDto Base,
    Uri HtmlUrl, DateTimeOffset CreatedAt, string? Body = null, bool Draft = false,
    DateTimeOffset? ClosedAt = null, DateTimeOffset? MergedAt = null, string? MergeableState = null,
    int? Commits = null, int? ChangedFiles = null,
    UserDto[]? RequestedReviewers = null, TeamDto[]? RequestedTeams = null);
internal sealed record CommitAuthorDto(string? Name);
internal sealed record CommitContentDto(CommitAuthorDto? Author, string Message);
internal sealed record CommitDto(string Sha, CommitContentDto Commit);
internal sealed record FileDto(string Filename, string Status, int Additions, int Deletions,
    string? PreviousFilename = null, string? BlobUrl = null, string? Patch = null);
internal sealed record ReviewDto(long Id, UserDto? User, string State, DateTimeOffset? SubmittedAt = null, string? Body = null);
internal sealed record BranchRuleDto(string Type, RuleParametersDto? Parameters = null);
internal sealed record RuleParametersDto(int? RequiredApprovingReviewCount = null,
    bool RequiredReviewThreadResolution = false, RequiredCheckDto[]? RequiredStatusChecks = null);
internal sealed record RequiredCheckDto(string Context, long? IntegrationId = null);
internal sealed record ComparisonDto(CommitDto[] Commits, int TotalCommits, CommitDto MergeBaseCommit);
