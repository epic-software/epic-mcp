using System.Net;
using System.Net.Http.Headers;

namespace Epic.ContractTests.LocalCopy;

/// <summary>
/// Puts the limits of a real host between local Epic and the reference host: a host that stops after a number of
/// writes, one that throttles after a number of writes, and one that takes requests up to a size.
/// </summary>
/// <param name="host">The host that answers what the limits let pass.</param>
internal sealed class InterruptibleHost(HttpMessageHandler host) : DelegatingHandler(host)
{
    private int _writes;

    /// <summary>
    /// Gets or sets how many writes reach the host before it answers 503, or <see langword="null"/> for a host that stays up.
    /// </summary>
    internal int? WritesBeforeStop { get; set; }

    /// <summary>
    /// Gets or sets how many writes reach the host before it answers 429 with the time to wait, or
    /// <see langword="null"/> for a host without such a limit.
    /// </summary>
    internal int? WritesBeforeThrottle { get; set; }

    /// <summary>
    /// Gets or sets the largest body that the host takes in one request, in bytes, or <see langword="null"/> for a
    /// host without such a limit. A larger one is answered with 413.
    /// </summary>
    internal long? LargestBodyBytes { get; set; }

    /// <summary>
    /// Gets how many writes reached the host since the last <see cref="Reset"/>.
    /// </summary>
    internal int Writes => _writes;

    /// <summary>
    /// Starts counting again, with a host without limits.
    /// </summary>
    internal void Reset()
    {
        _writes = 0;
        WritesBeforeStop = null;
        WritesBeforeThrottle = null;
        LargestBodyBytes = null;
    }

    /// <inheritdoc/>
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        bool write = request.Method != HttpMethod.Get;
        if (WritesBeforeStop is { } limit && _writes >= limit)
        {
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        }

        if (write && WritesBeforeThrottle is { } allowed && _writes >= allowed)
        {
            var throttled = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            throttled.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(7));
            return throttled;
        }

        if (write && LargestBodyBytes is { } largest && request.Content?.Headers.ContentLength > largest)
        {
            return new HttpResponseMessage(HttpStatusCode.RequestEntityTooLarge);
        }

        HttpResponseMessage response = await base.SendAsync(request, cancellationToken);
        if (write)
        {
            _writes++;
        }

        return response;
    }
}
