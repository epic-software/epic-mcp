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
internal sealed partial class GitHubApiConnection(HttpClient http, Func<string?> readToken)
{
    private static readonly Uri Endpoint = new("https://api.github.com/");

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

            using HttpResponseMessage response = await SendAsync(HttpMethod.Get, next, null, isWrite: false, token);
            T[] items = await ReadAsync<T[]>(response, token);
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
            next = Next(response, new Uri(Endpoint, next), repositoryId);
        }
        return result;
    }

    /// <summary>
    /// Uses concrete response metadata so malformed JSON cannot escape as property-access exceptions.
    /// </summary>
    internal async Task<T> GetAsync<T>(string path, CancellationToken token)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, path, null, isWrite: false, token);
        return await ReadAsync<T>(response, token);
    }

    /// <summary>
    /// Preserves continuation for endpoints whose paged collection is inside an object.
    /// </summary>
    internal async Task<(T Data, string? Next)> GetPageAsync<T>(string path, CancellationToken token, long? repositoryId = null)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, path, null, isWrite: false, token);
        return (await ReadAsync<T>(response, token), Next(response, new Uri(Endpoint, path), repositoryId));
    }

    /// <summary>
    /// Dispatches a write once; response loss never authorizes an automatic replay.
    /// </summary>
    internal async Task<T> WriteAsync<T, TBody>(HttpMethod method, string path, TBody body, CancellationToken token)
    {
        using HttpResponseMessage response = await SendAsync(method, path, JsonSerializer.Serialize(body, Info<TBody>()), isWrite: true, token);
        return await ReadAsync<T>(response, token);
    }

    /// <summary>
    /// Allows successful bodyless deletion without trying to parse JSON.
    /// </summary>
    internal async Task DeleteAsync(string path, CancellationToken token)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Delete, path, null, isWrite: true, token);
    }

    /// <summary>
    /// Rejects partial GraphQL results instead of turning a failed field into empty evidence.
    /// </summary>
    internal async Task<T> QueryAsync<T, TVariables>(string query, TVariables variables, CancellationToken token)
    {
        var body = JsonSerializer.Serialize(new GraphRequest<TVariables>(query, variables), Info<GraphRequest<TVariables>>());
        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, "graphql", body, isWrite: false, token);
        GraphResponse<T> envelope = await ReadAsync<GraphResponse<T>>(response, token);
        if (envelope.Errors is { Length: > 0 } || envelope.Data is null)
        {
            throw Failure("GitHub could not read complete evidence. Check repository and pull request read permissions.", PullRequestFailureKind.IncompleteDetail);
        }

        return envelope.Data;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? body, bool isWrite, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!Uri.TryCreate(Endpoint, path, out Uri? uri) || uri.Scheme != Endpoint.Scheme || uri.Authority != Endpoint.Authority || uri.UserInfo.Length != 0)
        {
            throw Failure("GitHub returned an unsupported API address.", PullRequestFailureKind.InvalidResponse);
        }

        var secret = readToken();
        if (string.IsNullOrWhiteSpace(secret))
        {
            throw Failure("Set EPIC_GITHUB_TOKEN on the Epic host with repository access.", PullRequestFailureKind.MissingCredentials);
        }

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

            HttpResponseMessage response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            if ((response.RequestMessage ?? request).RequestUri != uri)
            {
                response.Dispose();
                throw new InvalidOperationException("The GitHub HTTP client must not follow redirects.");
            }
            if (response.IsSuccessStatusCode)
            {
                return response;
            }

            if ((int)response.StatusCode is >= 300 and < 400)
            {
                response.Dispose();
                throw Failure("GitHub redirected this request. The repository may be renamed or transferred. Update the origin remote.", PullRequestFailureKind.Unavailable);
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
                response.Dispose();
                throw new GitHubRulesUnavailableException();
            }
            response.Dispose();
            throw Failure(kind switch
            {
                PullRequestFailureKind.Authentication => "GitHub rejected the configured credentials.",
                PullRequestFailureKind.Permission => "The GitHub token lacks permission for this operation.",
                PullRequestFailureKind.RateLimit => "GitHub rate limited this operation. Wait before retrying.",
                PullRequestFailureKind.Validation => "GitHub rejected the operation's arguments or source location.",
                _ => "The GitHub resource is unavailable. Check repository access and connectivity."
            }, kind);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or FormatException)
        {
            throw Failure(isWrite ? "Could not communicate with GitHub. A dispatched write may have completed." : "Could not communicate with GitHub.",
                PullRequestFailureKind.Unavailable);
        }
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

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken token)
    {
        try
        {
            await using Stream stream = await response.Content.ReadAsStreamAsync(token);
            return await JsonSerializer.DeserializeAsync(stream, Info<T>(), token) ?? throw InvalidResponse();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is JsonException or NotSupportedException or IOException or HttpRequestException or OperationCanceledException)
        {
            throw InvalidResponse();
        }
    }

    private static JsonTypeInfo<T> Info<T>() => (JsonTypeInfo<T>)(GitHubJsonContext.Default.GetTypeInfo(typeof(T))
        ?? throw new InvalidOperationException("Missing GitHub serialization metadata."));

    private static string? Next(HttpResponseMessage response, Uri current, long? repositoryId)
    {
        if (!response.Headers.TryGetValues("Link", out IEnumerable<string>? headers))
        {
            return null;
        }

        string? result = null;
        foreach (var header in headers)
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
    /// Keeps all malformed response failures independent of provider content.
    /// </summary>
    internal static PullRequestAccessException InvalidResponse() => Failure("GitHub returned malformed provider data.", PullRequestFailureKind.InvalidResponse);

    /// <summary>
    /// Keeps actionable failures safe at the Reviews boundary.
    /// </summary>
    internal static PullRequestAccessException Failure(string message, PullRequestFailureKind kind) => new(message, kind);
}

internal sealed record GraphRequest<T>(string Query, T Variables);
internal sealed record GraphResponse<T>(T? Data, GraphError[]? Errors = null);
internal sealed record GraphError(string? Type = null);
