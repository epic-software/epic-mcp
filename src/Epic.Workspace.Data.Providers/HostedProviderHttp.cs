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
/// Failed reads are logged here with the provider host, route and any available status, because
/// the application reports them as hidden or unavailable. A missing commit is an expected result.
/// A token, a query string and a response body are never logged.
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

    private const int ErrorResponseLimit = 16 * 1024;
    private readonly ILogger _logger = logger ?? NullLogger.Instance;

    /// <summary>
    /// Reads provider metadata from a successful JSON response through the selected connection.
    /// </summary>
    /// <exception cref="WorkspaceProviderException">The provider returned an unavailable or malformed response.</exception>
    internal async Task<JsonElement> JsonAsync(WorkspaceProviderConnection connection, Uri route, CancellationToken cancellationToken) =>
        (await ReadJsonAsync(connection, route, requiredStatus: null, readContinuations: false, allowMissingCommit: false,
            cancellationToken).ConfigureAwait(false)).Value;

    /// <summary>
    /// Reads an exact commit response, requiring HTTP 200 and treating HTTP 404 as an absent or hidden commit.
    /// </summary>
    /// <exception cref="WorkspaceProviderException">The provider returned an unavailable, incomplete or malformed response.</exception>
    internal async Task<JsonElement?> CommitJsonAsync(WorkspaceProviderConnection connection, Uri route, CancellationToken cancellationToken)
    {
        (JsonElement value, _) = await ReadJsonAsync(connection, route, HttpStatusCode.OK, readContinuations: false,
            allowMissingCommit: true, cancellationToken).ConfigureAwait(false);
        return value.ValueKind == JsonValueKind.Undefined ? null : value;
    }

    /// <summary>
    /// Reads one complete Azure DevOps metadata page and preserves its continuation headers for the next request.
    /// </summary>
    internal Task<(JsonElement Value, string[] Continuations)> JsonPageAsync(WorkspaceProviderConnection connection, Uri route,
        CancellationToken cancellationToken) =>
        ReadJsonAsync(connection, route, HttpStatusCode.OK, readContinuations: true, allowMissingCommit: false, cancellationToken);

    /// <summary>
    /// Reads the exact bytes of one bounded Git blob.
    /// </summary>
    internal async Task<byte[]> BlobAsync(WorkspaceProviderConnection connection, Uri route, string mediaType, int sizeLimit,
        CancellationToken cancellationToken) =>
        (await ReadAsync(connection, route, mediaType, sizeLimit, HttpStatusCode.OK, readContinuations: false,
            allowMissingCommit: false, cancellationToken).ConfigureAwait(false)).Bytes;

    /// <inheritdoc />
    public void Dispose() => client.Dispose();

    private async Task<(JsonElement Value, string[] Continuations)> ReadJsonAsync(WorkspaceProviderConnection connection, Uri route,
        HttpStatusCode? requiredStatus, bool readContinuations, bool allowMissingCommit, CancellationToken cancellationToken)
    {
        (byte[] bytes, string[] continuations, bool missingCommit) = await ReadAsync(connection, route, "application/json", ResponseLimit,
            requiredStatus, readContinuations, allowMissingCommit, cancellationToken).ConfigureAwait(false);
        if (missingCommit)
        {
            return (default, []);
        }

        try
        {
            using var document = JsonDocument.Parse(bytes);
            return (document.RootElement.Clone(), continuations);
        }
        catch (JsonException error)
        {
            throw WorkspaceProviderException.InvalidMetadata("The provider returned invalid metadata.", error);
        }
    }

    private async Task<(byte[] Bytes, string[] Continuations, bool MissingCommit)> ReadAsync(WorkspaceProviderConnection connection, Uri route,
        string mediaType, int sizeLimit, HttpStatusCode? requiredStatus, bool readContinuations, bool allowMissingCommit,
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
            if (await IsRateLimitedAsync(connection, response, deadline.Token).ConfigureAwait(false))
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

            if (allowMissingCommit && response.StatusCode == HttpStatusCode.NotFound)
            {
                return ([], [], true);
            }

            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                ProviderReadLog.Hidden(_logger, route.Host, route.AbsolutePath, (int)response.StatusCode);
                throw WorkspaceProviderException.NotFound("The requested content is unavailable through this provider connection.");
            }

            if (!response.IsSuccessStatusCode || requiredStatus.HasValue && response.StatusCode != requiredStatus.Value)
            {
                throw Failed(route, response.StatusCode, "The provider could not complete the read.");
            }

            byte[] bytes = await ReadBoundedAsync(response.Content, sizeLimit, deadline.Token).ConfigureAwait(false)
                ?? throw Failed(route, response.StatusCode, "The provider response exceeded the inspection size limit.");
            string[] continuations = readContinuations && response.Headers.TryGetValues("x-ms-continuationtoken", out IEnumerable<string>? values)
                ? values.ToArray()
                : [];
            return (bytes, continuations, false);
        }
        catch (Exception error) when (error is HttpRequestException or IOException
            || error is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            ProviderReadLog.Incomplete(_logger, error, route.Host, route.AbsolutePath);
            throw WorkspaceProviderException.Unavailable("The provider could not complete the read.", error);
        }
    }

    private static async Task<bool> IsRateLimitedAsync(WorkspaceProviderConnection connection, HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            return true;
        }

        if (response.StatusCode != HttpStatusCode.Forbidden)
        {
            return false;
        }

        if (response.Headers.RetryAfter is not null
            || response.Headers.TryGetValues("X-RateLimit-Remaining", out IEnumerable<string>? limits) && limits.Contains("0"))
        {
            return true;
        }

        return connection.Provider == "GitHub"
            && await HasGitHubSecondaryLimitMessageAsync(response.Content, cancellationToken).ConfigureAwait(false);
    }

    // GitHub can signal secondary throttling with only the error message, including on anonymous reads.
    private static async Task<bool> HasGitHubSecondaryLimitMessageAsync(HttpContent content, CancellationToken cancellationToken)
    {
        byte[]? body = await ReadBoundedAsync(content, ErrorResponseLimit, cancellationToken).ConfigureAwait(false);
        if (body is null)
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            JsonElement error = document.RootElement;
            return error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out JsonElement message)
                && message.ValueKind == JsonValueKind.String
                && message.GetString()!.Contains("secondary rate limit", StringComparison.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static async Task<byte[]?> ReadBoundedAsync(HttpContent content, int sizeLimit, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength > sizeLimit)
        {
            return null;
        }

        await using Stream stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var output = new MemoryStream();
        var buffer = new byte[8192];
        while (true)
        {
            int count = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (count == 0)
            {
                return output.ToArray();
            }

            if (output.Length + count > sizeLimit)
            {
                return null;
            }

            output.Write(buffer, 0, count);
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
