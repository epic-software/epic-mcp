using System.Globalization;
using System.Text.RegularExpressions;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.GitHub.Transport.Rest;

/// <summary>
/// Walks the pages of one REST collection and follows a continuation only when it stays on that collection.
/// </summary>
/// <remarks>
/// GitHub answers a route by owner and name with links in the form <c>/repositories/{id}</c>. Such a link is
/// followed only when the id is the repository this pager was given or has confirmed. A pager serves one
/// collection and one caller; it is not safe to share between threads.
/// </remarks>
internal sealed partial class RestLinkPager
{
    private readonly HashSet<string> _visited = new(StringComparer.Ordinal);
    private readonly GitHubRoute _collection;
    private long? _repositoryId;

    /// <summary>
    /// Starts at the first page of a collection.
    /// </summary>
    /// <param name="route">The collection, without paging parameters.</param>
    /// <param name="repositoryId">The repository the collection belongs to, when it is already known.</param>
    internal RestLinkPager(GitHubRoute route, long? repositoryId = null)
    {
        _collection = route;
        _repositoryId = repositoryId;

        char separator = route.Path.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        MoveTo(string.Create(CultureInfo.InvariantCulture, $"{route.Path}{separator}per_page={GitHubPaging.PageSize}&page=1"));
    }

    /// <summary>
    /// Gets the page to request, or nothing after the last page.
    /// </summary>
    internal GitHubRoute? Next { get; private set; }

    /// <summary>
    /// Learns the repository from an item of the collection, and rejects items of two different repositories.
    /// </summary>
    internal void ConfirmRepository(long? repositoryId)
    {
        if (repositoryId is not > 0 || (_repositoryId is { } known && known != repositoryId))
        {
            throw GitHubFailure.InvalidResponse();
        }

        _repositoryId = repositoryId;
    }

    /// <summary>
    /// Moves to the continuation that came with the current page, after checking where it leads.
    /// </summary>
    /// <param name="linkHeaders">The <c>Link</c> header values of the response for the current page.</param>
    internal void Advance(IReadOnlyList<string> linkHeaders)
    {
        if (Next is not { } current)
        {
            throw new InvalidOperationException("The collection has no page to continue from.");
        }

        string? continuation = ReadContinuation(linkHeaders, new Uri(GitHubRoutes.Endpoint, current.Path), _repositoryId);
        if (continuation is null)
        {
            Next = null;
            return;
        }

        MoveTo(continuation);
    }

    private void MoveTo(string path)
    {
        if (!_visited.Add(path) || _visited.Count > GitHubPaging.MaximumPages)
        {
            throw new PullRequestAccessException(
                "GitHub returned an incomplete or repeating REST page.",
                PullRequestFailureKind.IncompleteDetail);
        }

        // A page keeps the template and the repository of its collection, and with them its credential.
        Next = _collection with { Path = path };
    }

    private static string? ReadContinuation(IReadOnlyList<string> linkHeaders, Uri current, long? repositoryId)
    {
        Uri endpoint = GitHubRoutes.Endpoint;
        string? continuation = null;

        foreach (string header in linkHeaders)
        {
            foreach (Match link in LinkRegex().Matches(header))
            {
                if (!link.Groups[2].Value.Split(' ').Contains("next", StringComparer.Ordinal))
                {
                    continue;
                }

                if (continuation is not null
                    || !Uri.TryCreate(current, link.Groups[1].Value, out Uri? next)
                    || next.Scheme != endpoint.Scheme
                    || next.Authority != endpoint.Authority
                    || next.UserInfo.Length != 0
                    || next.Fragment.Length != 0
                    || !IsSameCollection(current, next, repositoryId))
                {
                    throw new PullRequestAccessException(
                        "GitHub returned an invalid continuation address.",
                        PullRequestFailureKind.InvalidResponse);
                }

                continuation = next.AbsoluteUri;
            }
        }

        return continuation;
    }

    private static bool IsSameCollection(Uri current, Uri next, long? repositoryId)
    {
        if (next.AbsolutePath == current.AbsolutePath)
        {
            return true;
        }

        string[] segments = current.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (repositoryId is not > 0 || segments.Length < 4 || segments[0] != "repos")
        {
            return false;
        }

        // GitHub paginates owner/name routes through the immutable repository ID returned by the provider.
        string canonical = "/repositories/" + repositoryId.Value.ToString(CultureInfo.InvariantCulture)
            + "/" + string.Join('/', segments.Skip(3));
        return next.AbsolutePath == canonical;
    }

    [GeneratedRegex(
        """
        <([^>]+)>\s*;\s*rel="([^"]+)"
        """,
        RegexOptions.CultureInvariant)]
    private static partial Regex LinkRegex();
}
