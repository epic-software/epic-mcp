using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using Epic.Providers.Http;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;

namespace Epic.Connectors.GitHub.Transport;

/// <summary>
/// Sends GitHub API calls through the host pipeline under the grant and deadline of each call.
/// </summary>
public sealed class GitHubTransport(HttpMessageHandler pipeline, TimeProvider clock) : IDisposable
{
    private static readonly ProductInfoHeaderValue s_userAgent = new("Epic.Connectors.GitHub", "1.0");
    private readonly HttpMessageInvoker _sender = new(pipeline, disposeHandler: false);
    private const string ApiVersion = "2026-03-10";

    /// <summary>
    /// Lets Workspace inspect a bounded response under the same deadline as the send.
    /// </summary>
    public Task<TResult> ReadAsync<TResult>(Uri address, string routeTemplate, string mediaType, ProviderCredential credential,
        TimeSpan budget, Func<HttpResponseMessage, CancellationToken, Task<TResult>> read, CancellationToken cancellationToken) =>
        ReadWorkspaceAsync(GitHubRequest.Read(new(address.AbsoluteUri, routeTemplate)), mediaType, credential, budget, read, cancellationToken);

    private async Task<TResult> ReadWorkspaceAsync<TResult>(GitHubRequest request, string mediaType, ProviderCredential credential,
        TimeSpan budget, Func<HttpResponseMessage, CancellationToken, Task<TResult>> read, CancellationToken cancellationToken)
    {
        using Activity? activity = GitHubDiagnostics.Start(request);
        return await SendAsync(request, credential, ProviderGrant.Workspace, budget, activity, read, cancellationToken, mediaType)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Keeps the deadline and activity alive until the caller has classified and read the response.
    /// </summary>
    internal async Task<TResult> SendAsync<TResult>(GitHubRequest request, ProviderCredential credential, ProviderGrant grant, TimeSpan budget, Activity? activity,
        Func<HttpResponseMessage, CancellationToken, Task<TResult>> read, CancellationToken cancellationToken,
        string mediaType = "application/vnd.github+json")
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var operation = new ProviderOperation(clock, budget, cancellationToken);
        bool dispatched = false;
        try
        {
            Uri endpoint = GitHubRoutes.Endpoint;
            if (!Uri.TryCreate(endpoint, request.Route.Path, out Uri? address)
                || address.Scheme != endpoint.Scheme || address.Authority != endpoint.Authority
                || address.UserInfo.Length != 0 || address.Fragment.Length != 0)
            {
                throw GitHubFailure.UnsupportedAddress();
            }

            if (credential.Provider != "GitHub" || credential.Grant != grant || credential.IsInvalid || credential.Secret is null && !credential.IsAnonymous)
            {
                throw new InvalidOperationException("The GitHub request requires an admitted credential.");
            }

            using var message = new HttpRequestMessage(request.Method, address);
            if (credential.Secret is { } secret)
            {
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
            }
            message.Headers.UserAgent.Add(s_userAgent);
            message.Headers.Accept.ParseAdd(mediaType);
            message.Headers.Add("X-GitHub-Api-Version", ApiVersion);
            message.Content = request.CreateContent?.Invoke();

            operation.Token.ThrowIfCancellationRequested();
            dispatched = true;
            return await ProviderRequest.ReadAsync(_sender, message, operation, !request.IsWrite, activity, ReadResponseAsync)
                .ConfigureAwait(false);

            Task<TResult> ReadResponseAsync(HttpResponseMessage response, CancellationToken token)
            {
                GitHubDiagnostics.RecordResponse(activity, response.StatusCode);
                if ((response.RequestMessage ?? message).RequestUri != address)
                {
                    throw new InvalidOperationException("The GitHub HTTP client must not follow redirects.");
                }
                return read(response, token);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested && !(request.TrackWriteOutcome && dispatched))
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or IOException or ProviderUnreachableException)
        {
            GitHubDiagnostics.RecordFailure(activity, PullRequestFailureKind.Unavailable, error);
            throw new ProviderUnreachableException(dispatched);
        }
    }

    /// <summary>
    /// Keeps credentials on the admitted origin and renews pooled connections for DNS changes.
    /// </summary>
    public static SocketsHttpHandler CreatePrimaryHandler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = TimeSpan.FromSeconds(15),
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    };

    /// <inheritdoc />
    public void Dispose() => _sender.Dispose();
}
