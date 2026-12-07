using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.GitHub.Transport;

/// <summary>
/// Sends one request to the GitHub API origin and nowhere else.
/// </summary>
/// <remarks>
/// It owns what every request shares: the origin guard, the credentials, the deadline, the repeats of a read and
/// the lifetime of each response. The timeout of the HTTP client is the deadline of one whole operation: every
/// attempt, the waits between attempts and the reading of the response body. A read is repeated after a
/// transient failure, because it changes nothing at GitHub. A write is sent once: a lost answer must never
/// become a second write.
/// </remarks>
internal sealed class GitHubApiConnection
{
    private const int MaximumReadRetries = 2;
    private const int FirstRetryDelayMilliseconds = 250;
    private const string ApiVersion = "2026-03-10";

    private static readonly TimeSpan s_maximumRetryAfter = TimeSpan.FromSeconds(5);
    private static readonly ProductInfoHeaderValue s_userAgent = new("Epic.Connectors.GitHub", "1.0");
    private static readonly MediaTypeWithQualityHeaderValue s_accept = new("application/vnd.github+json");

    private readonly HttpClient _http;
    private readonly Func<string?> _readToken;
    private readonly string _missingTokenMessage;
    private readonly TimeProvider _clock;

    /// <summary>
    /// Borrows the HTTP client of the host, which must not follow redirects.
    /// </summary>
    internal GitHubApiConnection(HttpClient http, Func<string?> readToken, string missingTokenMessage, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(readToken);
        ArgumentException.ThrowIfNullOrWhiteSpace(missingTokenMessage);
        ArgumentNullException.ThrowIfNull(clock);

        _http = http;
        _readToken = readToken;
        _missingTokenMessage = missingTokenMessage;
        _clock = clock;
    }

    /// <summary>
    /// Runs one operation from request to parsed answer.
    /// </summary>
    /// <param name="request">What to send. Its content is created again for every attempt.</param>
    /// <param name="read">Turns a successful response into the result, before the response is released.</param>
    /// <param name="expectedFailure">A refusal the caller expects, with the result to return for it; or nothing.</param>
    /// <param name="cancellationToken">Cancels the operation on behalf of the caller.</param>
    internal async Task<TResult> SendAsync<TResult>(
        GitHubRequest request,
        Func<HttpResponseMessage, Activity?, CancellationToken, Task<TResult>> read,
        GitHubExpectedFailure<TResult>? expectedFailure,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using Activity? activity = GitHubDiagnostics.Start(request);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (_http.Timeout != Timeout.InfiniteTimeSpan)
        {
            deadline.CancelAfter(_http.Timeout);
        }

        bool dispatched = false;
        try
        {
            Uri address = Resolve(request.Route);
            string token = ReadToken();

            for (int attempt = 0; ; attempt++)
            {
                GitHubDiagnostics.RecordRepeat(activity, attempt);
                TimeSpan delay;
                try
                {
                    using HttpRequestMessage message = CreateMessage(request, address, token);
                    if (request.TrackWriteOutcome)
                    {
                        deadline.Token.ThrowIfCancellationRequested();
                        dispatched = true;
                    }

                    using HttpResponseMessage response = await _http.SendAsync(
                        message, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);

                    GitHubDiagnostics.RecordResponse(activity, response.StatusCode);

                    if ((response.RequestMessage ?? message).RequestUri != address)
                    {
                        throw new InvalidOperationException("The GitHub HTTP client must not follow redirects.");
                    }

                    if (response.IsSuccessStatusCode)
                    {
                        return await read(response, activity, deadline.Token).ConfigureAwait(false);
                    }

                    PullRequestFailureKind kind = GitHubFailure.Classify(response);

                    if (expectedFailure is not null)
                    {
                        string? providerMessage = await GitHubJson.ReadErrorMessageAsync(
                            response, deadline.Token).ConfigureAwait(false);

                        if (expectedFailure.Matches(new GitHubError(kind, providerMessage)))
                        {
                            return expectedFailure.Result;
                        }
                    }

                    if (request.IsWrite || attempt >= MaximumReadRetries || GetRetryDelay(response, attempt) is not { } wait)
                    {
                        throw GitHubFailure.FromResponse(response, kind, request.IsWrite, _clock.GetUtcNow());
                    }

                    delay = wait;
                }
                catch (HttpRequestException) when (!request.IsWrite && attempt < MaximumReadRetries)
                {
                    delay = GetBackoff(attempt);
                }

                await Task.Delay(delay, _clock, deadline.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested && !dispatched)
        {
            // The request observed the deadline token, which is linked to the caller's. The caller cancelled,
            // so the caller gets its own token back.
            throw new OperationCanceledException(cancellationToken);
        }
        catch (PullRequestAccessException failure)
        {
            GitHubDiagnostics.RecordFailure(activity, failure.Kind);
            throw;
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException
            || (request.TrackWriteOutcome && error is IOException))
        {
            PullRequestAccessException failure = GitHubFailure.Unreachable(request.TrackWriteOutcome ? dispatched : request.IsWrite);
            GitHubDiagnostics.RecordFailure(activity, failure.Kind, error);
            throw failure;
        }
    }

    private static Uri Resolve(GitHubRoute route)
    {
        Uri endpoint = GitHubRoutes.Endpoint;

        if (!Uri.TryCreate(endpoint, route.Path, out Uri? address)
            || address.Scheme != endpoint.Scheme
            || address.Authority != endpoint.Authority
            || address.UserInfo.Length != 0)
        {
            throw GitHubFailure.UnsupportedAddress();
        }

        return address;
    }

    private string ReadToken()
    {
        string? token = _readToken();

        if (string.IsNullOrWhiteSpace(token))
        {
            throw GitHubFailure.MissingToken(_missingTokenMessage);
        }

        if (token.Any(character => char.IsControl(character) || !char.IsAscii(character)))
        {
            throw GitHubFailure.UnusableToken();
        }

        return token;
    }

    private static HttpRequestMessage CreateMessage(GitHubRequest request, Uri address, string token)
    {
        var message = new HttpRequestMessage(request.Method, address);
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        message.Headers.UserAgent.Add(s_userAgent);
        message.Headers.Accept.Add(s_accept);
        message.Headers.Add("X-GitHub-Api-Version", ApiVersion);
        message.Content = request.CreateContent?.Invoke();
        return message;
    }

    /// <summary>
    /// Repeats only what GitHub reports as a passing fault, and never waits longer than a caller would accept unasked.
    /// </summary>
    private TimeSpan? GetRetryDelay(HttpResponseMessage response, int attempt)
    {
        if (response.StatusCode is not (HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout))
        {
            return null;
        }

        if (GitHubFailure.ReadRetryAfter(response, _clock.GetUtcNow()) is not { } requested)
        {
            return GetBackoff(attempt);
        }

        return requested <= s_maximumRetryAfter ? requested : null;
    }

    private static TimeSpan GetBackoff(int attempt) => TimeSpan.FromMilliseconds(FirstRetryDelayMilliseconds << attempt);
}
