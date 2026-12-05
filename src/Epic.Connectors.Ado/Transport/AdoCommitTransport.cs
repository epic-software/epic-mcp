using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.Ado.Transport;

/// <summary>
/// Pages the commits of an admitted pull request using the operation's credentials.
/// </summary>
internal sealed class AdoCommitTransport(AdoOrganizationUrl organization, string personalAccessToken, HttpClient? client = null)
    : IAdoPullRequestCommitPages
{
    // Each request carries the current PAT. Redirects and cookies must not move state between operations.
    private static readonly HttpClient s_client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
    private readonly AuthenticationHeaderValue _authentication = new("Basic",
        Convert.ToBase64String(Encoding.UTF8.GetBytes(":" + personalAccessToken)));

    /// <inheritdoc />
    public async Task<AdoPullRequestCommitPage> ReadCommitPageAsync(string project, string repository, int pullRequest,
        string? continuationToken, CancellationToken cancellationToken)
    {
        string route = organization.Value.AbsoluteUri.TrimEnd('/') + "/" + Uri.EscapeDataString(project)
            + "/_apis/git/repositories/" + Uri.EscapeDataString(repository) + "/pullRequests/"
            + pullRequest.ToString(CultureInfo.InvariantCulture) + "/commits?api-version=7.1&$top=100";
        if (continuationToken is not null)
        {
            route += "&continuationToken=" + Uri.EscapeDataString(continuationToken);
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(route));
        request.Headers.Authorization = _authentication;
        using HttpResponseMessage response = await (client ?? s_client).SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        CommitEnvelope? envelope = await response.Content.ReadFromJsonAsync<CommitEnvelope>(cancellationToken).ConfigureAwait(false);
        if (envelope?.Value is null)
        {
            throw AdoFailure.InvalidResponse();
        }

        var commits = new List<PullRequestCommitDto>(envelope.Value.Count);
        foreach (Commit? item in envelope.Value)
        {
            if (item?.CommitId is not string id || item.Author?.Name is not string author)
            {
                throw AdoFailure.InvalidResponse();
            }
            commits.Add(new(id, author, item.Comment ?? string.Empty));
        }

        string? next = response.Headers.TryGetValues("x-ms-continuationtoken", out IEnumerable<string>? values)
            ? values.FirstOrDefault() : null;
        return new(commits, string.IsNullOrEmpty(next) ? null : next);
    }

    private sealed record CommitEnvelope(List<Commit?>? Value);
    private sealed record Commit(string? CommitId, Author? Author, string? Comment);
    private sealed record Author(string? Name);
}
