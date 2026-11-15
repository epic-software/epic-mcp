using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.GitHub.Transport;

/// <summary>
/// Keeps recovery kinds and safe messages the same for every operation. No provider text enters a failure.
/// </summary>
/// <remarks>
/// A failure says that a write may have completed in three cases only: no answer came back, GitHub answered
/// with a server error, or its answer to an accepted write cannot be read. Every other failure of a write is a
/// refusal, and a refused write was not applied.
/// </remarks>
internal static class GitHubFailure
{
    /// <summary>
    /// Reports an answer that cannot be used. An answer to a write arrived after GitHub accepted the write, so
    /// that failure says the write happened.
    /// </summary>
    internal static PullRequestAccessException InvalidResponse(bool isWrite = false) => new(
        isWrite
            ? "GitHub accepted the write, but its answer could not be read. Check the pull request before retrying."
            : "GitHub returned malformed provider data.",
        PullRequestFailureKind.InvalidResponse)
    {
        WriteMayHaveCompleted = isWrite
    };

    /// <summary>
    /// Reports evidence that is shorter than GitHub announced, instead of presenting it as complete.
    /// </summary>
    internal static PullRequestAccessException Incomplete(string evidence) => new(
        $"GitHub returned incomplete {evidence}. The PR may exceed API limits or have changed.",
        PullRequestFailureKind.IncompleteDetail);

    /// <summary>
    /// Reports a pull request that moved between two reads of the same retrieval.
    /// </summary>
    internal static PullRequestAccessException StaleRevision() => new(
        "The GitHub pull request changed during retrieval. Reload its evidence.",
        PullRequestFailureKind.StaleRevision);

    /// <summary>
    /// Reports a request that got no answer. A write may still have arrived.
    /// </summary>
    internal static PullRequestAccessException Unreachable(bool isWrite) => new(
        isWrite
            ? "Could not communicate with GitHub. A dispatched write may have completed."
            : "Could not communicate with GitHub.",
        PullRequestFailureKind.Unavailable)
    {
        WriteMayHaveCompleted = isWrite
    };

    internal static PullRequestAccessException UnsupportedAddress() => new(
        "GitHub returned an unsupported API address.",
        PullRequestFailureKind.InvalidResponse);

    internal static PullRequestAccessException MissingToken(string instruction) => new(
        instruction,
        PullRequestFailureKind.MissingCredentials);

    /// <summary>
    /// Reports a token that a header cannot carry. Such a request would fail before it leaves and look like an outage.
    /// </summary>
    internal static PullRequestAccessException UnusableToken() => new(
        "The configured GitHub token contains a line break or another character that cannot be sent. Set it again without surrounding whitespace.",
        PullRequestFailureKind.MissingCredentials);

    /// <summary>
    /// Chooses the recovery kind from the status code and the rate limit headers alone.
    /// </summary>
    internal static PullRequestFailureKind Classify(HttpResponseMessage response) => response.StatusCode switch
    {
        HttpStatusCode.Unauthorized => PullRequestFailureKind.Authentication,
        HttpStatusCode.TooManyRequests => PullRequestFailureKind.RateLimit,
        HttpStatusCode.Forbidden when response.Headers.RetryAfter is not null || IsRateLimitExhausted(response) => PullRequestFailureKind.RateLimit,
        HttpStatusCode.Forbidden => PullRequestFailureKind.Permission,
        HttpStatusCode.UnprocessableEntity or HttpStatusCode.BadRequest => PullRequestFailureKind.Validation,
        _ => PullRequestFailureKind.Unavailable
    };

    /// <summary>
    /// Describes a refused request in the connector's own words.
    /// </summary>
    internal static PullRequestAccessException FromResponse(
        HttpResponseMessage response,
        PullRequestFailureKind kind,
        bool isWrite,
        DateTimeOffset now)
    {
        if ((int)response.StatusCode is >= 300 and < 400)
        {
            return new PullRequestAccessException(
                "GitHub redirected this request. The repository may be renamed or transferred. Update the origin remote.",
                PullRequestFailureKind.Unavailable);
        }

        // A server or gateway error does not say whether GitHub applied the write before it failed.
        if (isWrite && (int)response.StatusCode >= 500)
        {
            return new PullRequestAccessException(
                "GitHub answered with a server error. A dispatched write may have completed.",
                PullRequestFailureKind.Unavailable)
            {
                WriteMayHaveCompleted = true
            };
        }

        string message = kind switch
        {
            PullRequestFailureKind.Authentication => "GitHub rejected the configured credentials.",
            PullRequestFailureKind.Permission => "The GitHub token lacks permission for this operation.",
            PullRequestFailureKind.RateLimit => DescribeRateLimit(ReadRateLimitWait(response, now)),
            PullRequestFailureKind.Validation => "GitHub rejected the operation's arguments or source location.",
            _ => "The GitHub resource is unavailable. Check repository access and connectivity."
        };

        return new PullRequestAccessException(message, kind);
    }

    /// <summary>
    /// Reads how long GitHub asks a client to wait, from a number of seconds or from a date.
    /// </summary>
    internal static TimeSpan? ReadRetryAfter(HttpResponseMessage response, DateTimeOffset now)
    {
        RetryConditionHeaderValue? header = response.Headers.RetryAfter;
        TimeSpan? wait = header?.Delta ?? (header?.Date is { } date ? date - now : null);
        return wait < TimeSpan.Zero ? TimeSpan.Zero : wait;
    }

    private static bool IsRateLimitExhausted(HttpResponseMessage response) =>
        response.Headers.TryGetValues("X-RateLimit-Remaining", out IEnumerable<string>? remaining) && remaining.Contains("0");

    private static TimeSpan? ReadRateLimitWait(HttpResponseMessage response, DateTimeOffset now)
    {
        if (ReadRetryAfter(response, now) is { } requested)
        {
            return requested;
        }

        if (!response.Headers.TryGetValues("X-RateLimit-Reset", out IEnumerable<string>? values)
            || !long.TryParse(values.FirstOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out long reset)
            || reset > DateTimeOffset.MaxValue.ToUnixTimeSeconds())
        {
            return null;
        }

        TimeSpan wait = DateTimeOffset.FromUnixTimeSeconds(reset) - now;
        return wait < TimeSpan.Zero ? TimeSpan.Zero : wait;
    }

    private static string DescribeRateLimit(TimeSpan? wait)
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
}
