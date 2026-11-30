using System.Net;
using System.Text.Json;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Epic.Workspace.Data.Providers;

/// <summary>
/// Bounds provider reads and applies the operator's credential policy on the requested connection.
/// </summary>
/// <remarks>
/// Every failed read is logged here with the provider host, the route and the status, because the
/// application reports a failed source to its caller only as hidden or unavailable. A token, a query
/// string and a response body are never logged.
/// </remarks>
/// <param name="client">The client that sends the requests. The owner of this instance disposes it.</param>
/// <param name="credentials">The operator's approval of a credential per workspace and endpoint.</param>
/// <param name="logger">Receives one entry per failed read, or null to log nothing.</param>
internal sealed class HostedProviderHttp(HttpClient client, ProviderCredentialScopes credentials, ILogger? logger = null) : IDisposable
{
    /// <summary>
    /// Caps the size of both metadata and source objects received from a provider.
    /// </summary>
    internal const int ResponseLimit = 4 * 1024 * 1024;

    private readonly ILogger _logger = logger ?? NullLogger.Instance;

    /// <summary>
    /// Reads provider metadata from a route built by the selected adapter.
    /// </summary>
    internal async Task<JsonElement> JsonAsync(WorkspaceProviderConnection connection, Uri route, CancellationToken cancellationToken)
    {
        byte[] bytes = await ReadAsync(connection, route, "application/json", ResponseLimit, cancellationToken).ConfigureAwait(false);
        try
        {
            using var document = JsonDocument.Parse(bytes);
            return document.RootElement.Clone();
        }
        catch (JsonException error)
        {
            throw WorkspaceProviderException.Unavailable("The provider returned invalid metadata.", error);
        }
    }

    /// <summary>
    /// Reads the exact bytes of one bounded Git blob.
    /// </summary>
    internal Task<byte[]> BlobAsync(WorkspaceProviderConnection connection, Uri route, string mediaType, int sizeLimit,
        CancellationToken cancellationToken) => ReadAsync(connection, route, mediaType, sizeLimit, cancellationToken);

    /// <inheritdoc />
    public void Dispose() => client.Dispose();

    private async Task<byte[]> ReadAsync(WorkspaceProviderConnection connection, Uri route, string mediaType, int sizeLimit,
        CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        using var request = new HttpRequestMessage(HttpMethod.Get, route);
        request.Headers.UserAgent.ParseAdd("Epic/1.0");
        request.Headers.Accept.ParseAdd(mediaType);
        request.Headers.Authorization = credentials.For(connection);
        try
        {
            using HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token)
                .ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.TooManyRequests ||
                response.StatusCode == HttpStatusCode.Forbidden && (response.Headers.RetryAfter is not null
                    || response.Headers.TryGetValues("X-RateLimit-Remaining", out IEnumerable<string>? limits) && limits.Contains("0")))
            {
                throw Failed(route, response.StatusCode, "The provider is limiting reads. Try again later.");
            }

            // A refused credential is an outage of this connection. Reporting it as hidden content would
            // make retained evidence look as if it had never been recorded. A provider answers 403 as well
            // as 401 when it refuses a credential it knows, for example after single sign-on is enforced
            // or a permission is withdrawn.
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden && request.Headers.Authorization is not null)
            {
                throw Failed(route, response.StatusCode, "The provider refused the credential approved for this connection.");
            }

            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                ProviderReadLog.Hidden(_logger, route.Host, route.AbsolutePath, (int)response.StatusCode);
                throw WorkspaceProviderException.NotFound("The requested content is unavailable through this provider connection.");
            }

            if (!response.IsSuccessStatusCode)
            {
                throw Failed(route, response.StatusCode, "The provider could not complete the read.");
            }

            if (response.Content.Headers.ContentLength > sizeLimit)
            {
                throw Failed(route, response.StatusCode, "The provider response exceeded the inspection size limit.");
            }

            await using Stream stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
            using var output = new MemoryStream();
            var buffer = new byte[8192];
            while (true)
            {
                int count = await stream.ReadAsync(buffer, deadline.Token).ConfigureAwait(false);
                if (count == 0)
                {
                    return output.ToArray();
                }

                if (output.Length + count > sizeLimit)
                {
                    throw Failed(route, response.StatusCode, "The provider response exceeded the inspection size limit.");
                }

                output.Write(buffer, 0, count);
            }
        }
        catch (Exception error) when (error is HttpRequestException or IOException
            || error is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            ProviderReadLog.Incomplete(_logger, error, route.Host, route.AbsolutePath);
            throw WorkspaceProviderException.Unavailable("The provider could not complete the read.", error);
        }
    }

    private WorkspaceProviderException Failed(Uri route, HttpStatusCode status, string message)
    {
        ProviderReadLog.Failed(_logger, route.Host, route.AbsolutePath, (int)status, message);
        return WorkspaceProviderException.Unavailable(message);
    }
}

/// <summary>
/// Holds the log entries of a provider read. A query string is left out because it can carry a path or a ref.
/// </summary>
internal static partial class ProviderReadLog
{
    /// <summary>
    /// Logs an answer that is reported to the caller as hidden content.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Information, Message = "Provider read of {Host}{Path} answered {Status} and is reported as hidden.")]
    internal static partial void Hidden(ILogger logger, string host, string path, int status);

    /// <summary>
    /// Logs an answer that is reported to the caller as an unavailable source.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Provider read of {Host}{Path} answered {Status}: {Reason}")]
    internal static partial void Failed(ILogger logger, string host, string path, int status, string reason);

    /// <summary>
    /// Logs a read that ended without an answer: a transport fault or the deadline of one request.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Provider read of {Host}{Path} did not complete.")]
    internal static partial void Incomplete(ILogger logger, Exception error, string host, string path);
}
