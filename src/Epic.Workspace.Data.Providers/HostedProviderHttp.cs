using System.Globalization;
using System.Net;
using System.Text.Json;
using Epic.Connectors.Ado.Transport;
using Epic.Connectors.GitHub.Transport;
using Epic.Providers.Http;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using HostedRead = (byte[] Bytes, string[] Continuations, bool MissingCommit);

namespace Epic.Workspace.Data.Providers;

/// <summary>
/// Classifies and bounds hosted reads over the shared provider transports.
/// </summary>
/// <remarks>
/// Failed reads are logged here with the provider, route template and any available status, because
/// the application reports them as hidden or unavailable. A read is logged once, for the answer its caller
/// receives: an attempt that the pipeline sends again leaves no entry. A missing commit is an expected result.
/// A token, a query string and a response body are never logged.
/// </remarks>
/// <param name="send">Sends a read through the selected provider pipeline.</param>
/// <param name="clock">Interprets the date form of a provider wait.</param>
/// <param name="credentials">The operator's approval of a credential per workspace and endpoint.</param>
/// <param name="logger">Receives one entry per failed read, or null to log nothing.</param>
internal sealed class HostedProviderHttp(HostedProviderHttp.Send send, IProviderCredentials credentials, TimeProvider clock, ILogger? logger = null)
{
    /// <summary>
    /// Caps the size of both metadata and source objects received from a provider.
    /// </summary>
    internal const int ResponseLimit = 4 * 1024 * 1024;

    private static readonly TimeSpan s_readBudget = TimeSpan.FromSeconds(10);
    private const int ErrorResponseLimit = 16 * 1024;
    private readonly ILogger _logger = logger ?? NullLogger.Instance;

    /// <summary>
    /// Binds the hosted reader to one provider so another provider's pipeline stays lazy.
    /// </summary>
    internal HostedProviderHttp(GitHubTransport transport, IProviderCredentials credentials, TimeProvider clock, ILogger? logger)
        : this((_, route, mediaType, credential, read, token) => route.AnonymousActivity is not null
            ? transport.ReadOnceAsync(route.Address, route.Template, mediaType, credential, s_readBudget, read, token)
            : transport.ReadAsync(route.Address, route.Template, mediaType, credential, s_readBudget, read, token),
            credentials, clock, logger)
    {
    }

    /// <summary>
    /// Keeps Azure Boards and Repos reads independent of GitHub composition.
    /// </summary>
    internal HostedProviderHttp(AdoTransport transport, IProviderCredentials credentials, TimeProvider clock, ILogger? logger)
        : this((connection, route, mediaType, credential, read, token) => route.PullRequestQuery is { } query
            ? transport.QueryCommitPullRequestsAsync(connection.ServiceUrl, query.Project, query.RepositoryId, query.Commits,
                route.Template, credential, s_readBudget, read, token)
            : transport.ReadAsync(connection.ServiceUrl, route.Address, route.Template, mediaType, credential, s_readBudget, read, token),
            credentials, clock, logger)
    {
    }

    /// <summary>
    /// Lets the selected provider consume the response within its attempt budget.
    /// </summary>
    internal delegate Task<HostedRead> Send(WorkspaceProviderConnection connection, HostedProviderRoute route,
        string mediaType, ProviderCredential credential, Func<HttpResponseMessage, CancellationToken, Task<HostedRead>> read,
        CancellationToken cancellationToken);

    /// <summary>
    /// Measures the lifetime and request budget of verified hosted observations.
    /// </summary>
    internal TimeProvider Clock => clock;

    /// <summary>
    /// Admits the current workspace credential before a caller chooses anonymous activity behavior.
    /// </summary>
    internal ProviderCredential WorkspaceCredential(WorkspaceProviderConnection connection)
    {
        ProviderCredential credential = credentials.ForConnection(connection);
        ValidateCredential(connection, credential);
        return credential;
    }

    /// <summary>
    /// Uses the credential that the GitHub activity dispatcher admitted and accounted for.
    /// </summary>
    internal async Task<JsonElement?> GitHubActivityJsonAsync(WorkspaceProviderConnection connection, HostedProviderRoute route,
        ProviderCredential credential, bool allowMissingCommit, CancellationToken cancellationToken)
    {
        (JsonElement value, _) = await ReadJsonAsync(connection, route, HttpStatusCode.OK,
            readContinuations: false, allowMissingCommit, cancellationToken, credential).ConfigureAwait(false);
        return value.ValueKind == JsonValueKind.Undefined ? null : value;
    }

    /// <summary>
    /// Reads provider metadata from a successful JSON response through the selected connection.
    /// </summary>
    /// <exception cref="WorkspaceProviderException">The provider returned an unavailable or malformed response.</exception>
    internal async Task<JsonElement> JsonAsync(WorkspaceProviderConnection connection, HostedProviderRoute route, CancellationToken cancellationToken) =>
        (await ReadJsonAsync(connection, route, requiredStatus: null, readContinuations: false, allowMissingCommit: false,
            cancellationToken).ConfigureAwait(false)).Value;

    /// <summary>
    /// Applies hosted read policy to the Azure DevOps commit-to-pull-request query.
    /// </summary>
    internal async Task<JsonElement> QueryCommitPullRequestsAsync(WorkspaceProviderConnection connection, string project, Guid repositoryId,
        IReadOnlyList<GitObjectId> commits, CancellationToken cancellationToken)
    {
        var route = new HostedProviderRoute(connection.ServiceUrl, "/{organization}/{project}/_apis/git/repositories/{id}/pullrequestquery")
        {
            PullRequestQuery = new(project, repositoryId, commits)
        };
        return (await ReadJsonAsync(connection, route, HttpStatusCode.OK, readContinuations: false, allowMissingCommit: false,
            cancellationToken).ConfigureAwait(false)).Value;
    }

    /// <summary>
    /// Reads an exact commit response, requiring HTTP 200 and treating HTTP 404 as an absent or hidden commit.
    /// </summary>
    /// <exception cref="WorkspaceProviderException">The provider returned an unavailable, incomplete or malformed response.</exception>
    internal async Task<JsonElement?> CommitJsonAsync(WorkspaceProviderConnection connection, HostedProviderRoute route, CancellationToken cancellationToken)
    {
        (JsonElement value, _) = await ReadJsonAsync(connection, route, HttpStatusCode.OK, readContinuations: false,
            allowMissingCommit: true, cancellationToken).ConfigureAwait(false);
        return value.ValueKind == JsonValueKind.Undefined ? null : value;
    }

    /// <summary>
    /// Reads one complete Azure DevOps metadata page and preserves its continuation headers for the next request.
    /// </summary>
    internal Task<(JsonElement Value, string[] Continuations)> JsonPageAsync(WorkspaceProviderConnection connection, HostedProviderRoute route,
        CancellationToken cancellationToken) =>
        ReadJsonAsync(connection, route, HttpStatusCode.OK, readContinuations: true, allowMissingCommit: false, cancellationToken);

    /// <summary>
    /// Reads the exact bytes of one bounded Git blob.
    /// </summary>
    internal async Task<byte[]> BlobAsync(WorkspaceProviderConnection connection, HostedProviderRoute route, string mediaType, int sizeLimit,
        CancellationToken cancellationToken) =>
        (await ReadAsync(connection, route, mediaType, sizeLimit, HttpStatusCode.OK, readContinuations: false,
            allowMissingCommit: false, cancellationToken).ConfigureAwait(false)).Bytes;

    private async Task<(JsonElement Value, string[] Continuations)> ReadJsonAsync(WorkspaceProviderConnection connection, HostedProviderRoute route,
        HttpStatusCode? requiredStatus, bool readContinuations, bool allowMissingCommit, CancellationToken cancellationToken,
        ProviderCredential? pinnedCredential = null)
    {
        (byte[] bytes, string[] continuations, bool missingCommit) = await ReadAsync(connection, route, "application/json", ResponseLimit,
            requiredStatus, readContinuations, allowMissingCommit, cancellationToken, pinnedCredential).ConfigureAwait(false);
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

    private async Task<HostedRead> ReadAsync(WorkspaceProviderConnection connection, HostedProviderRoute route,
        string mediaType, int sizeLimit, HttpStatusCode? requiredStatus, bool readContinuations, bool allowMissingCommit,
        CancellationToken cancellationToken, ProviderCredential? pinnedCredential = null)
    {
        ProviderCredential credential = pinnedCredential ?? credentials.ForConnection(connection);
        ValidateCredential(connection, credential);

        // The pipeline hands the reader every attempt, also one it sends again. The reader therefore only
        // notes the answer it refused, and the entry is written once, for the answer the caller receives.
        (HttpStatusCode Status, string? Reason)? refused = null;
        try
        {
            return await send(connection, route, mediaType, credential, ReadResponseAsync, cancellationToken).ConfigureAwait(false);
        }
        catch (ProviderUnreachableException failure)
        {
            // The failure itself is not attached: an error report prints the cause of an exception. The entry
            // keeps what stopped the read, in a word of the transport.
            ProviderReadLog.Incomplete(_logger, connection.Provider, route.Template, failure.Cause);
            throw WorkspaceProviderException.Unavailable("The provider could not complete the read.");
        }
        catch (WorkspaceProviderException) when (refused is not null)
        {
            (HttpStatusCode status, string? reason) = refused.Value;
            if (reason is null)
            {
                ProviderReadLog.Hidden(_logger, connection.Provider, route.Template, (int)status);
            }
            else
            {
                ProviderReadLog.Failed(_logger, connection.Provider, route.Template, (int)status, reason);
            }

            throw;
        }

        WorkspaceProviderException Failed(HttpStatusCode status, string message)
        {
            refused = (status, message);
            return WorkspaceProviderException.Unavailable(message);
        }

        async Task<(byte[] Bytes, string[] Continuations, bool MissingCommit)> ReadResponseAsync(
            HttpResponseMessage response, CancellationToken token)
        {
            refused = null;
            route.AnonymousActivity?.ObserveQuota(response);
            if (await IsRateLimitedAsync(connection, response, token).ConfigureAwait(false))
            {
                TimeSpan? delay = connection.Provider == "GitHub" ? ProviderThrottling.GitHubWait(response, clock.GetUtcNow())
                    : ProviderThrottling.RetryAfter(response, clock.GetUtcNow());
                string message = delay is { } wait
                    ? $"The provider is limiting reads. Wait {Math.Ceiling(wait.TotalSeconds).ToString(CultureInfo.InvariantCulture)} seconds before retrying."
                    : "The provider is limiting reads. Try again later.";
                throw Failed(response.StatusCode, message);
            }

            // A refused credential is an outage of this connection. Reporting it as hidden content would
            // make retained evidence look as if it had never been recorded. A provider answers 403 as well
            // as 401 when it refuses a credential it knows, for example after single sign-on is enforced
            // or a permission is withdrawn.
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden && !credential.IsAnonymous)
            {
                throw Failed(response.StatusCode, "The provider refused the credential approved for this connection.");
            }

            if (allowMissingCommit && response.StatusCode == HttpStatusCode.NotFound)
            {
                return ([], [], true);
            }

            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                refused = (response.StatusCode, null);
                throw WorkspaceProviderException.NotFound("The requested content is unavailable through this provider connection.");
            }

            if (!response.IsSuccessStatusCode || requiredStatus.HasValue && response.StatusCode != requiredStatus.Value)
            {
                TimeSpan? wait = ProviderThrottling.IsTransient(response.StatusCode)
                    ? ProviderThrottling.RetryAfter(response, clock.GetUtcNow()) : null;
                string message = wait is { } delay
                    ? $"The provider could not complete the read. Wait {Math.Ceiling(delay.TotalSeconds).ToString(CultureInfo.InvariantCulture)} seconds before retrying."
                    : "The provider could not complete the read.";
                throw Failed(response.StatusCode, message);
            }

            byte[] bytes = await ReadBoundedAsync(response.Content, sizeLimit, token).ConfigureAwait(false)
                ?? throw Failed(response.StatusCode, "The provider response exceeded the inspection size limit.");
            string[] continuations = readContinuations && response.Headers.TryGetValues("x-ms-continuationtoken", out IEnumerable<string>? values)
                ? values.ToArray()
                : [];
            return (bytes, continuations, false);
        }
    }

    private static void ValidateCredential(WorkspaceProviderConnection connection, ProviderCredential credential)
    {
        if (!credential.IsAdmittedFor(connection.Provider, ProviderGrant.Workspace))
        {
            throw WorkspaceProviderException.Unavailable("The approved provider credential is invalid.");
        }
    }

    private static async Task<bool> IsRateLimitedAsync(WorkspaceProviderConnection connection, HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.StatusCode == HttpStatusCode.TooManyRequests
            || connection.Provider == "GitHub" && ProviderThrottling.IsGitHubThrottle(response))
        {
            return true;
        }

        if (response.StatusCode != HttpStatusCode.Forbidden)
        {
            return false;
        }

        if (response.Headers.RetryAfter is not null)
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
}

/// <summary>
/// Pairs a concrete address with the safe route template used in diagnostics.
/// </summary>
internal readonly record struct HostedProviderRoute(Uri Address, string Template)
{
    /// <summary>
    /// Lets the Azure DevOps transport build the fixed query route and bounded body under its read grant.
    /// </summary>
    internal AdoCommitPullRequestQuery? PullRequestQuery { get; init; }

    /// <summary>
    /// Keeps an anonymous GitHub read to one dispatch and reports its quota to the same budget.
    /// </summary>
    internal GitHubAnonymousActivity? AnonymousActivity { get; init; }
}

/// <summary>
/// Carries the inputs to the transport-owned Azure DevOps query route.
/// </summary>
internal sealed record AdoCommitPullRequestQuery(string Project, Guid RepositoryId, IReadOnlyList<GitObjectId> Commits);

/// <summary>
/// Holds the log entries of a provider read without exposing addresses or exceptions.
/// </summary>
internal static partial class ProviderReadLog
{
    /// <summary>
    /// Logs an answer that is reported to the caller as hidden content.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Information, Message = "Provider read of {Provider} {RouteTemplate} answered {Status} and is reported as hidden.")]
    internal static partial void Hidden(ILogger logger, string provider, string routeTemplate, int status);

    /// <summary>
    /// Logs an answer that is reported to the caller as an unavailable source.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Provider read of {Provider} {RouteTemplate} answered {Status}: {Reason}")]
    internal static partial void Failed(ILogger logger, string provider, string routeTemplate, int status, string reason);

    /// <summary>
    /// Logs a read that ended without an answer: a transport fault or a deadline.
    /// </summary>
    /// <param name="logger">Receives the entry.</param>
    /// <param name="provider">The provider of the connection.</param>
    /// <param name="routeTemplate">The route without its values.</param>
    /// <param name="cause">What stopped the read, so that a name that does not resolve differs from a timeout.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Provider read of {Provider} {RouteTemplate} did not complete: {Cause}.")]
    internal static partial void Incomplete(ILogger logger, string provider, string routeTemplate, ProviderFailureCause cause);
}
