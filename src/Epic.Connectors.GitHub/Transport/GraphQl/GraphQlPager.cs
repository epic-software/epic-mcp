using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.GitHub.Transport.GraphQl;

/// <summary>
/// Detects repeating and missing cursors independently for each connection.
/// </summary>
internal sealed class GraphQlPager
{
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);

    /// <summary>
    /// Returns the cursor of the next page, or nothing after the last page.
    /// </summary>
    internal string? Advance(PageInfoDto page)
    {
        if (!page.HasNextPage)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(page.EndCursor) || !_seen.Add(page.EndCursor) || _seen.Count > GitHubPaging.MaximumPages)
        {
            throw new PullRequestAccessException("GitHub returned an incomplete evidence page.", PullRequestFailureKind.IncompleteDetail);
        }

        return page.EndCursor;
    }
}
