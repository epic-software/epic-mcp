using System.Globalization;
using System.Net.Http.Json;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;

namespace Epic.Connectors.Ado.Transport;

/// <summary>
/// Pages the commits of an admitted pull request using the operation's credentials.
/// </summary>
internal sealed class AdoCommitReader(AdoTransport transport, AdoOrganizationUrl organization, ProviderCredential credential,
    AdoTransport.SdkOperation operation)
    : IAdoPullRequestCommitPages
{
    /// <inheritdoc />
    public Task<AdoPullRequestCommitPage> ReadCommitPageAsync(string project, string repository, int pullRequest,
        string? continuationToken, CancellationToken cancellationToken)
    {
        string route = organization.Value.AbsoluteUri.TrimEnd('/') + "/" + Uri.EscapeDataString(project)
            + "/_apis/git/repositories/" + Uri.EscapeDataString(repository) + "/pullRequests/"
            + pullRequest.ToString(CultureInfo.InvariantCulture) + "/commits?api-version=7.1&$top=100";
        if (continuationToken is not null)
        {
            route += "&continuationToken=" + Uri.EscapeDataString(continuationToken);
        }

        return transport.SendReadAsync(organization, new Uri(route), "azure-devops/pull-request/commits",
            "application/json", credential, ProviderGrant.Host, operation.Deadline, ReadResponseAsync, cancellationToken);
    }

    private async Task<AdoPullRequestCommitPage> ReadResponseAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new AdoResponseFailure(response.StatusCode, transport.ReadRetryAfter(response));
        }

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
