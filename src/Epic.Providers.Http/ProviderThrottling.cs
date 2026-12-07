using System.Globalization;
using System.Net;

namespace Epic.Providers.Http;

/// <summary>
/// Interprets the same provider wait for retries and operator recovery text.
/// </summary>
public static class ProviderThrottling
{
    /// <summary>
    /// Gives retry decisions and failure handling a consistent view of transient response statuses.
    /// </summary>
    /// <param name="status">The status code of a response.</param>
    /// <returns>
    /// <see langword="true"/> for 408, 429, 502, 503 and 504: the answers after which the same request may
    /// succeed.
    /// </returns>
    public static bool IsTransient(HttpStatusCode status) => status is HttpStatusCode.RequestTimeout
        or HttpStatusCode.TooManyRequests or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable
        or HttpStatusCode.GatewayTimeout;

    /// <summary>
    /// Distinguishes GitHub's header-based throttles from permission failures.
    /// </summary>
    /// <param name="response">A response of GitHub. Only its status and headers are read.</param>
    /// <returns>
    /// <see langword="true"/> for 429, and for 403 with a <c>Retry-After</c> header or an exhausted rate limit.
    /// </returns>
    public static bool IsGitHubThrottle(HttpResponseMessage response) =>
        response.StatusCode == HttpStatusCode.TooManyRequests
        || response.StatusCode == HttpStatusCode.Forbidden
            && (response.Headers.RetryAfter is not null || IsGitHubQuotaExhausted(response));

    /// <summary>
    /// Interprets both forms of Retry-After against the operation clock.
    /// </summary>
    /// <param name="response">A response. Only its <c>Retry-After</c> header is read.</param>
    /// <param name="now">The current time, against which the date form of the header is measured.</param>
    /// <returns>
    /// The advertised wait, never negative, or <see langword="null"/> when the response advertises none.
    /// </returns>
    public static TimeSpan? RetryAfter(HttpResponseMessage response, DateTimeOffset now) =>
        response.Headers.RetryAfter is { } retry && (retry.Delta ?? retry.Date - now) is { } delay
            ? (delay < TimeSpan.Zero ? TimeSpan.Zero : delay) : null;

    /// <summary>
    /// Supplies a minimum wait when GitHub throttles without advertising Retry-After.
    /// </summary>
    /// <param name="response">A response of GitHub. Only its status and headers are read.</param>
    /// <param name="now">The current time, against which a reset time is measured.</param>
    /// <returns>
    /// The longer of the advertised wait and the time until an exhausted rate limit resets, one minute for a
    /// throttle that advertises neither, or <see langword="null"/> when the response is no throttle.
    /// </returns>
    public static TimeSpan? GitHubWait(HttpResponseMessage response, DateTimeOffset now)
    {
        TimeSpan? advertised = RetryAfter(response, now);
        if (IsGitHubQuotaExhausted(response)
            && response.Headers.TryGetValues("X-RateLimit-Reset", out IEnumerable<string>? values)
            && long.TryParse(values.FirstOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out long reset)
            && reset <= DateTimeOffset.MaxValue.ToUnixTimeSeconds())
        {
            TimeSpan wait = DateTimeOffset.FromUnixTimeSeconds(reset) - now;
            return wait > (advertised ?? TimeSpan.Zero) ? wait : advertised ?? TimeSpan.Zero;
        }

        return advertised ?? (IsGitHubThrottle(response) ? TimeSpan.FromMinutes(1) : null);
    }

    private static bool IsGitHubQuotaExhausted(HttpResponseMessage response) =>
        response.Headers.TryGetValues("X-RateLimit-Remaining", out IEnumerable<string>? remaining) && remaining.Contains("0");
}
