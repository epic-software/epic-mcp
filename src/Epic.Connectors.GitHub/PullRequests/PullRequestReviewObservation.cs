using Epic.Connectors.GitHub.PullRequests.Dtos;

namespace Epic.Connectors.GitHub.PullRequests;

/// <summary>
/// Preserves provider review facts independently of Reviews policy presentation.
/// </summary>
internal sealed record PullRequestReviewObservation(
    int ActiveThreads,
    int ResolvedThreads,
    int CommentCount,
    ProtectionDto? Protection,
    string? Decision,
    IReadOnlyList<CheckDto> Checks);
