using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Modules.Reviews;

/// <summary>
/// Keeps adapter selection in composition without adding provider detection to application ports.
/// </summary>
public sealed record PullRequestProviderRegistration(Func<string, bool> HandlesOrigin,
    IPullRequestQueryService Queries, IPullRequestCommentService Comments);
