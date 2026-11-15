using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.GitHub.Transport;

/// <summary>
/// Restricts credentials to one API origin and keeps provider failures outside Reviews.
/// </summary>
/// <remarks>
/// The timeout of the HTTP client is the deadline of one whole operation: every attempt, the waits between
/// attempts and the reading of the response body. A read is repeated after a transient failure; a write never is.
/// </remarks>
internal sealed partial class GitHubApiConnection(HttpClient http, Func<string?> readToken, string missingTokenMessage, TimeProvider clock)
{
    private const int MaximumReadRetries = 2;
    private const int FirstRetryDelayMilliseconds = 250;

    private static readonly Uri Endpoint = new("https://api.github.com/");
    private static readonly TimeSpan MaximumRetryAfter = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Retains response continuation metadata rather than guessing from collection length.
    /// </summary>
    internal async Task<IReadOnlyList<T>> ListAsync<T>(string path, CancellationToken token,
        long? repositoryId = null, Func<T, long?>? readRepositoryId = null)
    {
        var result = new List<T>();
        var next = path + (path.Contains('?') ? "&" : "?") + "per_page=100&page=1";
        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (next is not null)
        {
            if (!visited.Add(next) || visited.Count > 10000)
            {
                throw Failure("GitHub returned an incomplete or repeating REST page.", PullRequestFailureKind.IncompleteDetail);
            }

            (T[] items, string[] links) = await GetWithLinksAsync<T[]>(next, token);
            if (items.Any(item => item is null))
            {
                throw InvalidResponse();
            }

            if (readRepositoryId is not null)
            {
                foreach (T item in items)
                {
                    long? resolved = readRepositoryId(item);
                    if (resolved is not > 0 || repositoryId is { } expected && expected != resolved)
                    {
                        throw InvalidResponse();
                    }
                    repositoryId = resolved;
                }
            }
            result.AddRange(items);
            next = Next(links, new Uri(Endpoint, next), repositoryId);
        }
        return result;
    }

    /// <summary>
    /// Uses concrete response metadata so malformed JSON cannot escape as property-access exceptions.
    /// </summary>
    internal Task<T> GetAsync<T>(string path, CancellationToken token) =>
        ExecuteAsync(HttpMethod.Get, path, null, isWrite: false,
            static (response, deadline) => ReadAsync<T>(response, isWrite: false, deadline), token);

    /// <summary>
    /// Preserves continuation for endpoints whose paged collection is inside an object.
    /// </summary>
    internal async Task<(T Data, string? Next)> GetPageAsync<T>(string path, CancellationToken token, long? repositoryId = null)
    {
        (T data, string[] links) = await GetWithLinksAsync<T>(path, token);
        return (data, Next(links, new Uri(Endpoint, path), repositoryId));
    }

    /// <summary>
    /// Dispatches a write once; response loss never authorizes an automatic replay.
    /// </summary>
    internal Task<T> WriteAsync<T, TBody>(HttpMethod method, string path, TBody body, CancellationToken token) =>
        ExecuteAsync(method, path, JsonSerializer.Serialize(body, Info<TBody>()), isWrite: true,
            static (response, deadline) => ReadAsync<T>(response, isWrite: true, deadline), token);

    /// <summary>
    /// Allows successful bodyless deletion without trying to parse JSON.
    /// </summary>
    internal Task DeleteAsync(string path, CancellationToken token) =>
        ExecuteAsync(HttpMethod.Delete, path, null, isWrite: true, static (_, _) => Task.FromResult(true), token);

    /// <summary>
    /// Rejects partial GraphQL results instead of turning a failed field into empty evidence.
    /// </summary>
    internal async Task<T> QueryAsync<T, TVariables>(string query, TVariables variables, CancellationToken token)
    {
        var body = JsonSerializer.Serialize(new GraphRequest<TVariables>(query, variables), Info<GraphRequest<TVariables>>());
        GraphResponse<T> envelope = await ExecuteAsync(HttpMethod.Post, "graphql", body, isWrite: false,
            static (response, deadline) => ReadAsync<GraphResponse<T>>(response, isWrite: false, deadline), token);
        if (envelope.Errors is { Length: > 0 } || envelope.Data is null)
        {
            throw Failure("GitHub could not read complete evidence. Check repository and pull request read permissions.", PullRequestFailureKind.IncompleteDetail);
        }

        return envelope.Data;
    }

    private Task<(T Data, string[] Links)> GetWithLinksAsync<T>(string path, CancellationToken token) =>
        ExecuteAsync(HttpMethod.Get, path, null, isWrite: false,
            static async (response, deadline) => (await ReadAsync<T>(response, isWrite: false, deadline), LinkHeaders(response)), token);

    /// <summary>
    /// Owns one operation from request to parsed answer: its deadline, its attempts and the lifetime of each response.
    /// </summary>
    private async Task<TResult> ExecuteAsync<TResult>(HttpMethod method, string path, string? body, bool isWrite,
        Func<HttpResponseMessage, CancellationToken, Task<TResult>> read, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!Uri.TryCreate(Endpoint, path, out Uri? uri) || uri.Scheme != Endpoint.Scheme || uri.Authority != Endpoint.Authority || uri.UserInfo.Length != 0)
        {
            throw Failure("GitHub returned an unsupported API address.", PullRequestFailureKind.InvalidResponse);
        }

        var secret = readToken();
        if (string.IsNullOrWhiteSpace(secret))
        {
            throw Failure(missingTokenMessage, PullRequestFailureKind.MissingCredentials);
        }

        // A header cannot carry these characters, so the request would fail before it leaves and look like an outage.
        if (secret.Any(character => char.IsControl(character) || !char.IsAscii(character)))
        {
            throw Failure("The configured GitHub token contains a line break or another character that cannot be sent. Set it again without surrounding whitespace.",
                PullRequestFailureKind.MissingCredentials);
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        if (http.Timeout != Timeout.InfiniteTimeSpan)
        {
            deadline.CancelAfter(http.Timeout);
        }

        try
        {
            for (int attempt = 0; ; attempt++)
            {
                TimeSpan delay;
                try
                {
                    using var request = new HttpRequestMessage(method, uri);
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
                    request.Headers.UserAgent.ParseAdd("Epic.Connectors.GitHub/1.0");
                    request.Headers.Accept.ParseAdd("application/vnd.github+json");
                    request.Headers.Add("X-GitHub-Api-Version", "2026-03-10");
                    if (body is not null)
                    {
                        request.Content = new StringContent(body, Encoding.UTF8, "application/json");
                    }

                    using HttpResponseMessage response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
                    if ((response.RequestMessage ?? request).RequestUri != uri)
                    {
                        throw new InvalidOperationException("The GitHub HTTP client must not follow redirects.");
                    }
                    if (response.IsSuccessStatusCode)
                    {
                        return await read(response, deadline.Token);
                    }

                    Exception failure = await CreateFailureAsync(method, uri, response, deadline.Token);
                    if (isWrite || attempt >= MaximumReadRetries || RetryDelay(response, attempt) is not { } wait)
                    {
                        throw failure;
                    }
                    delay = wait;
                }
                catch (HttpRequestException) when (!isWrite && attempt < MaximumReadRetries)
                {
                    delay = Backoff(attempt);
                }

                await Task.Delay(delay, clock, deadline.Token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or FormatException)
        {
            throw Failure(isWrite ? "Could not communicate with GitHub. A dispatched write may have completed." : "Could not communicate with GitHub.",
                PullRequestFailureKind.Unavailable);
        }
    }

    private async Task<Exception> CreateFailureAsync(HttpMethod method, Uri uri, HttpResponseMessage response, CancellationToken token)
    {
        if ((int)response.StatusCode is >= 300 and < 400)
        {
            return Failure("GitHub redirected this request. The repository may be renamed or transferred. Update the origin remote.", PullRequestFailureKind.Unavailable);
        }
        PullRequestFailureKind kind = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => PullRequestFailureKind.Authentication,
            HttpStatusCode.TooManyRequests => PullRequestFailureKind.RateLimit,
            HttpStatusCode.Forbidden when response.Headers.RetryAfter is not null ||
                response.Headers.TryGetValues("X-RateLimit-Remaining", out IEnumerable<string>? remaining) && remaining.Contains("0") => PullRequestFailureKind.RateLimit,
            HttpStatusCode.Forbidden => PullRequestFailureKind.Permission,
            HttpStatusCode.UnprocessableEntity or HttpStatusCode.BadRequest => PullRequestFailureKind.Validation,
            _ => PullRequestFailureKind.Unavailable
        };
        if (kind == PullRequestFailureKind.Permission && method == HttpMethod.Get
            && await RulesUnavailableAsync(uri, response.Content, token))
        {
            return new GitHubRulesUnavailableException();
        }
        return Failure(kind switch
        {
            PullRequestFailureKind.Authentication => "GitHub rejected the configured credentials.",
            PullRequestFailureKind.Permission => "The GitHub token lacks permission for this operation.",
            PullRequestFailureKind.RateLimit => RateLimitMessage(RateLimitWait(response)),
            PullRequestFailureKind.Validation => "GitHub rejected the operation's arguments or source location.",
            _ => "The GitHub resource is unavailable. Check repository access and connectivity."
        }, kind);
    }

    /// <summary>
    /// Repeats only what GitHub reports as a passing fault, and never waits longer than a caller would accept unasked.
    /// </summary>
    private TimeSpan? RetryDelay(HttpResponseMessage response, int attempt)
    {
        if (response.StatusCode is not (HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout))
        {
            return null;
        }

        if (RetryAfter(response) is not { } requested)
        {
            return Backoff(attempt);
        }

        return requested <= MaximumRetryAfter ? requested : null;
    }

    private static TimeSpan Backoff(int attempt) => TimeSpan.FromMilliseconds(FirstRetryDelayMilliseconds << attempt);

    private TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        RetryConditionHeaderValue? header = response.Headers.RetryAfter;
        TimeSpan? wait = header?.Delta ?? (header?.Date is { } date ? date - clock.GetUtcNow() : null);
        return wait < TimeSpan.Zero ? TimeSpan.Zero : wait;
    }

    private TimeSpan? RateLimitWait(HttpResponseMessage response)
    {
        if (RetryAfter(response) is { } requested)
        {
            return requested;
        }

        if (!response.Headers.TryGetValues("X-RateLimit-Reset", out IEnumerable<string>? values)
            || !long.TryParse(values.FirstOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out long reset)
            || reset > DateTimeOffset.MaxValue.ToUnixTimeSeconds())
        {
            return null;
        }

        TimeSpan wait = DateTimeOffset.FromUnixTimeSeconds(reset) - clock.GetUtcNow();
        return wait < TimeSpan.Zero ? TimeSpan.Zero : wait;
    }

    private static string RateLimitMessage(TimeSpan? wait)
    {
        if (wait is not { } delay)
        {
            return "GitHub rate limited this operation. Wait before retrying.";
        }

        long seconds = Math.Max(1, (long)Math.Ceiling(delay.TotalSeconds));
        string duration = seconds == 1 ? "1 second"
            : seconds < 120 ? string.Create(CultureInfo.InvariantCulture, $"{seconds} seconds")
            : string.Create(CultureInfo.InvariantCulture, $"{(long)Math.Ceiling(delay.TotalMinutes)} minutes");
        return "GitHub rate limited this operation. Wait " + duration + " before retrying.";
    }

    private static async Task<bool> RulesUnavailableAsync(Uri uri, HttpContent content, CancellationToken token)
    {
        string[] segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length != 6 || segments[0] != "repos" || segments[3] != "rules" || segments[4] != "branches")
        {
            return false;
        }
        try
        {
            await using Stream stream = await content.ReadAsStreamAsync(token);
            using JsonDocument document = await JsonDocument.ParseAsync(stream, cancellationToken: token);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("message", out JsonElement message)
                && message.ValueKind == JsonValueKind.String
                && message.GetString() == "Upgrade to GitHub Pro or make this repository public to enable this feature.";
        }
        catch (Exception error) when (error is JsonException or NotSupportedException or IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// Leaves cancellation and the deadline to the operation, which knows whose token was cancelled.
    /// </summary>
    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, bool isWrite, CancellationToken token)
    {
        try
        {
            await using Stream stream = await response.Content.ReadAsStreamAsync(token);
            return await JsonSerializer.DeserializeAsync(stream, Info<T>(), token) ?? throw InvalidResponse(isWrite);
        }
        catch (Exception error) when (error is JsonException or NotSupportedException or IOException or HttpRequestException)
        {
            throw InvalidResponse(isWrite);
        }
    }

    private static JsonTypeInfo<T> Info<T>() => (JsonTypeInfo<T>)(GitHubJsonContext.Default.GetTypeInfo(typeof(T))
        ?? throw new InvalidOperationException("Missing GitHub serialization metadata."));

    private static string[] LinkHeaders(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Link", out IEnumerable<string>? headers) ? [.. headers] : [];

    private static string? Next(string[] links, Uri current, long? repositoryId)
    {
        string? result = null;
        foreach (var header in links)
        {
            foreach (Match match in Links().Matches(header))
            {
                if (!match.Groups[2].Value.Split(' ').Contains("next", StringComparer.Ordinal))
                {
                    continue;
                }

                if (result is not null || !Uri.TryCreate(current, match.Groups[1].Value, out Uri? next) ||
                    next.Scheme != Endpoint.Scheme || next.Authority != Endpoint.Authority || next.UserInfo.Length != 0 ||
                    !SameResource(current, next, repositoryId) || next.Fragment.Length != 0)
                {
                    throw Failure("GitHub returned an invalid continuation address.", PullRequestFailureKind.InvalidResponse);
                }

                result = next.AbsoluteUri;
            }
        }

        return result;
    }

    private static bool SameResource(Uri current, Uri next, long? repositoryId)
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

    [GeneratedRegex("<([^>]+)>\\s*;\\s*rel=\"([^\"]+)\"", RegexOptions.CultureInvariant)]
    private static partial Regex Links();

    /// <summary>
    /// Keeps all malformed response failures independent of provider content. For a write, the answer arrived
    /// after GitHub accepted it, so the failure says that the write happened.
    /// </summary>
    internal static PullRequestAccessException InvalidResponse(bool isWrite = false) => Failure(isWrite
        ? "GitHub accepted the write, but its answer could not be read. Check the pull request before retrying."
        : "GitHub returned malformed provider data.", PullRequestFailureKind.InvalidResponse);

    /// <summary>
    /// Keeps actionable failures safe at the Reviews boundary.
    /// </summary>
    internal static PullRequestAccessException Failure(string message, PullRequestFailureKind kind) => new(message, kind);
}

internal sealed record GraphRequest<T>(string Query, T Variables);
internal sealed record GraphResponse<T>(T? Data, GraphError[]? Errors = null);
internal sealed record GraphError(string? Type = null);
