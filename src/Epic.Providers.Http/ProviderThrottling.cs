using System.Globalization;
using System.Net;
using System.Text.Json;

namespace Epic.Providers.Http;

/// <summary>
/// Interprets the same provider wait for retries and operator recovery text.
/// </summary>
public static class ProviderThrottling
{
    private const int ErrorMessageLimit = 16 * 1024;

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
    /// The header counts whatever its value, also one that cannot be read as a wait.
    /// </returns>
    public static bool IsGitHubThrottle(HttpResponseMessage response) =>
        response.StatusCode == HttpStatusCode.TooManyRequests
        || response.StatusCode == HttpStatusCode.Forbidden
            && (response.Headers.Contains("Retry-After") || IsGitHubQuotaExhausted(response));

    /// <summary>
    /// Interprets both forms of Retry-After against the operation clock.
    /// </summary>
    /// <param name="response">A response. Only its <c>Retry-After</c> header is read.</param>
    /// <param name="now">The current time, against which the date form of the header is measured.</param>
    /// <returns>
    /// The advertised wait, never negative, or <see langword="null"/> when the response advertises none that can
    /// be read.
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
    /// throttle that advertises neither in a form that can be read, or <see langword="null"/> when the response
    /// advertises no wait and is no throttle.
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

    /// <summary>
    /// Reads the message with which GitHub explains an answer that is no success.
    /// </summary>
    /// <remarks>
    /// GitHub can throttle with a 403 that has no <c>Retry-After</c> header and no exhausted rate limit. Only
    /// the message of that answer tells it from a refused credential, see
    /// <see cref="IsGitHubSecondaryLimit"/>. At most 16 KiB of the body are read, and the body cannot be read
    /// a second time.
    /// </remarks>
    /// <param name="content">The body of an answer of GitHub that was not read yet.</param>
    /// <param name="cancellationToken">Cancels the read of the body.</param>
    /// <returns>
    /// The <c>message</c> of the error object, or <see langword="null"/> when the body is larger than the
    /// limit, is no JSON object or has no message that can be read as text.
    /// </returns>
    /// <exception cref="IOException">The body broke off.</exception>
    /// <exception cref="HttpRequestException">The body could not be received.</exception>
    /// <exception cref="OperationCanceledException">The read was cancelled.</exception>
    public static async Task<string?> GitHubErrorMessageAsync(HttpContent content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Headers.ContentLength > ErrorMessageLimit)
        {
            return null;
        }

        using var body = new MemoryStream();
        Stream stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            // The declared length is checked above. The read is capped as well, because a sender may declare
            // no length or a wrong one.
            var buffer = new byte[8192];
            int count;
            while ((count = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (body.Length + count > ErrorMessageLimit)
                {
                    return null;
                }

                body.Write(buffer, 0, count);
            }
        }

        try
        {
            using var document = JsonDocument.Parse(body.GetBuffer().AsMemory(0, (int)body.Length));
            JsonElement error = document.RootElement;
            return error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out JsonElement message)
                && message.ValueKind == JsonValueKind.String
                ? message.GetString()
                : null;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            // A message with a lone surrogate or with bytes that are no UTF-8 parses, and fails only when its
            // text is read.
            return null;
        }
    }

    /// <summary>
    /// Recognizes the secondary rate limit that GitHub reports in the message of a 403 and in no header.
    /// </summary>
    /// <param name="message">The message of the answer, as <see cref="GitHubErrorMessageAsync"/> reads it, or null.</param>
    /// <returns>
    /// <see langword="true"/> when the message names a secondary rate limit. Such an answer is a throttle
    /// and refuses no credential.
    /// </returns>
    public static bool IsGitHubSecondaryLimit(string? message) =>
        message?.Contains("secondary rate limit", StringComparison.OrdinalIgnoreCase) == true;

    private static bool IsGitHubQuotaExhausted(HttpResponseMessage response) =>
        response.Headers.TryGetValues("X-RateLimit-Remaining", out IEnumerable<string>? remaining) && remaining.Contains("0");
}
