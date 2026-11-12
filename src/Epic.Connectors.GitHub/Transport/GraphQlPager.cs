using Epic.Connectors.GitHub.PullRequests.Dtos;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.GitHub.Transport;

/// <summary>
/// Detects repeating and missing cursors independently for each connection.
/// </summary>
internal sealed class GraphQlPager
{
    private readonly HashSet<string> seen = new(StringComparer.Ordinal);

    internal string? Next(PageInfoDto page)
    {
        if (!page.HasNextPage) return null;
        if (string.IsNullOrWhiteSpace(page.EndCursor) || !seen.Add(page.EndCursor) || seen.Count > 10000)
            throw new PullRequestAccessException("GitHub returned an incomplete evidence page.", PullRequestFailureKind.IncompleteDetail);
        return page.EndCursor;
    }
}
