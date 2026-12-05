using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.Loader;
using System.Text;
using Microsoft.TeamFoundation.SourceControl.WebApi;
using Microsoft.VisualStudio.Services.Common;
using Microsoft.VisualStudio.Services.WebApi;

namespace Epic.Connectors.Ado.Transport;

/// <summary>
/// Owns one authenticated SDK connection, from which an operation resolves only the clients it uses.
/// </summary>
/// <remarks>
/// The SDK finds its converters by reflection. A module is loaded into its own load context, so every call
/// into the SDK that may reflect runs inside the load context of this assembly.
/// </remarks>
internal sealed class AdoConnection : IAdoConnection
{
    // The request is addressed to the admitted organization. A redirect cannot carry its credentials elsewhere.
    private static readonly HttpClient s_commitClient = new(new HttpClientHandler { AllowAutoRedirect = false });
    private readonly VssConnection _connection;
    private readonly Uri _organization;
    private readonly AuthenticationHeaderValue _authentication;

    /// <summary>
    /// Creates the connection. No request is sent and no client is resolved yet.
    /// </summary>
    /// <param name="organization">The organization that may receive the token.</param>
    /// <param name="personalAccessToken">The token. It must not be empty.</param>
    internal AdoConnection(AdoOrganizationUrl organization, string personalAccessToken)
    {
        ArgumentNullException.ThrowIfNull(organization);
        ArgumentException.ThrowIfNullOrWhiteSpace(personalAccessToken);
        using AssemblyLoadContext.ContextualReflectionScope reflection = EnterOwnLoadContext();
        _organization = organization.Value;
        _authentication = new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(":" + personalAccessToken)));
        _connection = new VssConnection(_organization, new VssBasicCredential(string.Empty, personalAccessToken));
    }

    /// <inheritdoc />
    public async Task<T> GetClientAsync<T>(CancellationToken cancellationToken) where T : VssHttpClientBase
    {
        using AssemblyLoadContext.ContextualReflectionScope reflection = EnterOwnLoadContext();
        return await _connection.GetClientAsync<T>(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<AdoPullRequestCommitPage> ReadCommitPageAsync(string project, string repository, int pullRequest,
        string? continuationToken, CancellationToken cancellationToken)
    {
        string route = _organization.AbsoluteUri.TrimEnd('/') + "/" + Uri.EscapeDataString(project)
            + "/_apis/git/repositories/" + Uri.EscapeDataString(repository) + "/pullRequests/"
            + pullRequest.ToString(CultureInfo.InvariantCulture) + "/commits?api-version=7.1&$top=100";
        if (continuationToken is not null)
        {
            route += "&continuationToken=" + Uri.EscapeDataString(continuationToken);
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(route));
        request.Headers.Authorization = _authentication;
        using HttpResponseMessage response = await s_commitClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        CommitEnvelope? page = await response.Content.ReadFromJsonAsync<CommitEnvelope>(cancellationToken).ConfigureAwait(false);
        string? next = response.Headers.TryGetValues("x-ms-continuationtoken", out IEnumerable<string>? values)
            ? values.FirstOrDefault() : null;
        return new(page?.Value, string.IsNullOrEmpty(next) ? null : next);
    }

    private sealed record CommitEnvelope(List<GitCommitRef>? Value);

    /// <inheritdoc />
    public void Dispose() => _connection.Dispose();

    private static AssemblyLoadContext.ContextualReflectionScope EnterOwnLoadContext() =>
        AssemblyLoadContext.EnterContextualReflection(typeof(AdoConnection).Assembly);
}
