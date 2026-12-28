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
/// <remarks>
/// A request leaves only for the GitHub API origin and only with a credential that was issued for GitHub under
/// the grant of the request. An instance holds no mutable state, is shared by all operations of the host and is
/// safe to use from any thread. Dispose it once, after the last operation ended.
/// </remarks>
/// <param name="pipeline">
/// The GitHub provider pipeline. The transport does not dispose it, because the composition that created it
/// also releases it.
/// </param>
/// <param name="clock">Measures operation budgets.</param>
public sealed class GitHubTransport(HttpMessageHandler pipeline, TimeProvider clock) : IDisposable
{
    private static readonly ProductInfoHeaderValue s_userAgent = new("Epic.Connectors.GitHub", "1.0");
    private readonly HttpMessageInvoker _sender = new(pipeline, disposeHandler: false);
    private const string ApiVersion = "2026-03-10";

    /// <summary>
    /// Names GitHub the way a credential names its provider.
    /// </summary>
    internal const string CredentialProvider = "GitHub";

    /// <summary>
    /// Lets Workspace inspect a bounded response under the same deadline as the send.
    /// </summary>
    /// <typeparam name="TResult">What the reader makes of the response.</typeparam>
    /// <param name="address">The API address to read. It must lie on the GitHub API origin.</param>
    /// <param name="routeTemplate">The route without its values, as diagnostics report it.</param>
    /// <param name="mediaType">The media type to accept.</param>
    /// <param name="credential">A workspace credential for GitHub: approved, or anonymous.</param>
    /// <param name="budget">The time the send, its retries and the read may take together.</param>
    /// <param name="read">
    /// Classifies and reads the response. It runs for every attempt, also one that is sent again, and must
    /// finish within the token it receives.
    /// </param>
    /// <param name="cancellationToken">Cancels the read on behalf of the caller.</param>
    /// <returns>The result of <paramref name="read"/> for the final response.</returns>
    /// <exception cref="PullRequestAccessException">The address lies outside the GitHub API origin. Nothing was sent.</exception>
    /// <exception cref="InvalidOperationException">
    /// The credential was not issued for a workspace read of GitHub, and nothing was sent; or the response came
    /// from another address than the request.
    /// </exception>
    /// <exception cref="ProviderUnreachableException">No usable answer arrived within the budget.</exception>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    public Task<TResult> ReadAsync<TResult>(Uri address, string routeTemplate, string mediaType, ProviderCredential credential,
        TimeSpan budget, Func<HttpResponseMessage, CancellationToken, Task<TResult>> read, CancellationToken cancellationToken) =>
        ReadWorkspaceAsync(GitHubRequest.Read(new(address.AbsoluteUri, routeTemplate)), mediaType, credential, budget, read, allowRetry: true, cancellationToken);

    /// <summary>
    /// Sends one attempt when the caller budgets each anonymous API request.
    /// </summary>
    public Task<TResult> ReadOnceAsync<TResult>(Uri address, string routeTemplate, string mediaType, ProviderCredential credential,
        TimeSpan budget, Func<HttpResponseMessage, CancellationToken, Task<TResult>> read, CancellationToken cancellationToken) =>
        ReadWorkspaceAsync(GitHubRequest.Read(new(address.AbsoluteUri, routeTemplate)), mediaType, credential, budget, read, allowRetry: false, cancellationToken);

    private async Task<TResult> ReadWorkspaceAsync<TResult>(GitHubRequest request, string mediaType, ProviderCredential credential,
        TimeSpan budget, Func<HttpResponseMessage, CancellationToken, Task<TResult>> read, bool allowRetry, CancellationToken cancellationToken)
    {
        using Activity? activity = GitHubDiagnostics.Start(request);
        using var operation = new ProviderOperation(clock, budget, cancellationToken);
        return await SendAsync(request, credential, ProviderGrant.Workspace, operation, activity, read, cancellationToken, mediaType, allowRetry)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Keeps the deadline and activity alive until the caller has classified and read the response.
    /// </summary>
    internal async Task<TResult> SendAsync<TResult>(GitHubRequest request, ProviderCredential credential, ProviderGrant grant, ProviderOperation operation, Activity? activity,
        Func<HttpResponseMessage, CancellationToken, Task<TResult>> read, CancellationToken cancellationToken,
        string mediaType = "application/vnd.github+json", bool allowRetry = true)
    {
        cancellationToken.ThrowIfCancellationRequested();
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

            if (!credential.IsAdmittedFor(CredentialProvider, grant) || !credential.CanBeSent)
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
            return await ProviderRequest.ReadAsync(_sender, message, operation, allowRetry && !request.IsWrite, activity, ReadResponseAsync, cancellationToken)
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
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested && !(request.IsWrite && dispatched))
        {
            // A cancelled read, and a write that was cancelled before it left, give the caller its own token
            // back. A write that left cannot be recalled, so its cancellation is reported as a failure below.
            throw new OperationCanceledException(cancellationToken);
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or IOException or ProviderUnreachableException)
        {
            var failure = ProviderUnreachableException.From(error, dispatched, cancellationToken.IsCancellationRequested);
            GitHubDiagnostics.RecordFailure(activity, PullRequestFailureKind.Unavailable, error, failure.Cause);
            throw failure;
        }
    }

    /// <summary>
    /// Keeps credentials on the admitted origin and renews pooled connections for DNS changes.
    /// </summary>
    /// <returns>
    /// A new primary handler that follows no redirect, keeps no cookies and gives up connecting after
    /// 15 seconds. The caller owns it.
    /// </returns>
    public static SocketsHttpHandler CreatePrimaryHandler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = TimeSpan.FromSeconds(15),
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    };

    /// <summary>
    /// Releases the sender. The pipeline stays with the composition that owns it.
    /// </summary>
    public void Dispose() => _sender.Dispose();
}
