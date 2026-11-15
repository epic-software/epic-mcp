using Epic.Connectors.GitHub.Transport.GraphQl;

namespace Epic.Connectors.GitHub.PullRequests.Dtos;

// Wire names are camelCase: these records are read and written through GitHubGraphQlJsonContext.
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
