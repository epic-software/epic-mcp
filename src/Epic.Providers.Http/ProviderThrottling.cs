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
    public static bool IsTransient(HttpStatusCode status) => status is HttpStatusCode.RequestTimeout
        or HttpStatusCode.TooManyRequests or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable
        or HttpStatusCode.GatewayTimeout;

    /// <summary>
    /// Distinguishes GitHub's header-based throttles from permission failures.
    /// </summary>
    public static bool IsGitHubThrottle(HttpResponseMessage response) =>
        response.StatusCode == HttpStatusCode.TooManyRequests
        || response.StatusCode == HttpStatusCode.Forbidden
            && (response.Headers.RetryAfter is not null || IsGitHubQuotaExhausted(response));

    /// <summary>
    /// Interprets both forms of Retry-After against the operation clock.
    /// </summary>
    public static TimeSpan? RetryAfter(HttpResponseMessage response, DateTimeOffset now) =>
        response.Headers.RetryAfter is { } retry && (retry.Delta ?? retry.Date - now) is { } delay
            ? (delay < TimeSpan.Zero ? TimeSpan.Zero : delay) : null;

    /// <summary>
    /// Supplies a minimum wait when GitHub throttles without advertising Retry-After.
    /// </summary>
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
