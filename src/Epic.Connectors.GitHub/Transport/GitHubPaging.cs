namespace Epic.Connectors.GitHub.Transport;

/// <summary>
/// Keeps the page size and the page limit of REST and GraphQL paging in one place.
/// </summary>
internal static class GitHubPaging
{
    internal const int PageSize = 100;

    /// <summary>
    /// Stops a provider that keeps announcing another page.
    /// </summary>
    internal const int MaximumPages = 10_000;
}
