using System.Net;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Diagnostics;

/// <summary>
/// Maps the HTTP statuses with the same recovery meaning for the pull request providers.
/// </summary>
internal static class ProviderHttpFailure
{
    /// <summary>
    /// Classifies a status without inspecting provider text or provider-specific throttling headers.
    /// </summary>
    internal static PullRequestFailureKind Classify(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized => PullRequestFailureKind.Authentication,
        HttpStatusCode.Forbidden => PullRequestFailureKind.Permission,
        HttpStatusCode.TooManyRequests => PullRequestFailureKind.RateLimit,
        HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity => PullRequestFailureKind.Validation,
        _ => PullRequestFailureKind.Unavailable
    };
}
