using System.Net.Http.Headers;
using Epic.Infra.Hosted.Addressing;
using Epic.Infra.Hosted.SignIn;

namespace Epic.Infra.Hosted.Http;

/// <summary>
/// Sends requests of local Epic to the configured host as the signed-in person.
/// </summary>
/// <remarks>
/// <para>The access token goes to the configured host and nowhere else: every address comes from
/// <see cref="HostAddress.Resolve(string)"/>, and no redirect is followed. The token appears in no exception of this class.</para>
/// <para>A read is sent once more after a failure that an immediate repeat can cure. A write, and a request that asks the
/// host to issue something, is never repeated by itself, with one exception: the host carried nothing out for a request that it answered with 401, so after a
/// renewed token that request is sent once more, whether it reads or writes. Each of the two repeats happens once
/// for one request at most, so a read is sent three times at most and a write twice: a renewed token gives a read no
/// second repeat for a failure of the first kind. Status 401 counts as soon as it arrives: its body is not read, so
/// nothing about that body can hide the refusal.</para>
/// <para>A request is sent as one sign-in: the one that is kept when the request starts. A token that is renewed before
/// the request is sent, because the kept one is about to expire, comes from that same sign-in, and so does the token for
/// the repeat after a 401. When the person signed in again in between, perhaps as somebody else, the request is not
/// sent, or not sent again, and the caller learns that the sign-in changed
/// (<see cref="HostUnavailableReason.SignInChanged"/>) and that this request was not sent. This holds for one
/// request. An operation of several requests is held to one sign-in by the <see cref="SignInScope"/> that its caller
/// starts: without one, the next request is sent as the sign-in that is kept by then.</para>
/// <para>Every request names local Epic and the version of its build (<see cref="HostUserAgent"/>), and nothing
/// else about its sender.</para>
/// </remarks>
/// <param name="settings">What connects local Epic to the host.</param>
/// <param name="transport">The HTTP client.</param>
/// <param name="tokens">The source of the access token.</param>
public sealed class HostConnection(HostSettings settings, HostTransport transport, IHostAccessTokens tokens)
{
    private const int Unauthorized = 401;

    /// <summary>
    /// Reads a resource of the host.
    /// </summary>
    /// <param name="path">The absolute path, with escaped segments.</param>
    /// <param name="accept">The media type to ask for.</param>
    /// <param name="maximumAnswerBytes">The largest body to accept.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The answer, whatever its status.</returns>
    /// <exception cref="HostSignInRequiredException">There is no sign-in that the host accepts.</exception>
    /// <exception cref="HostUnavailableException">There is no usable answer.</exception>
    public Task<HostAnswer> ReadAsync(string path, string accept, int maximumAnswerBytes, CancellationToken cancellationToken) =>
        SendAsync(new(HttpMethod.Get, settings.Address.Resolve(path), accept, null, maximumAnswerBytes), cancellationToken);

    /// <summary>
    /// Reads a resource of the host with query values.
    /// </summary>
    /// <param name="path">The absolute path, with escaped segments.</param>
    /// <param name="query">The names and values of the query, as they are. They are escaped before they are sent.</param>
    /// <param name="accept">The media type to ask for.</param>
    /// <param name="maximumAnswerBytes">The largest body to accept.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The answer, whatever its status.</returns>
    /// <exception cref="HostSignInRequiredException">There is no sign-in that the host accepts.</exception>
    /// <exception cref="HostUnavailableException">There is no usable answer.</exception>
    public Task<HostAnswer> ReadAsync(string path, IReadOnlyList<KeyValuePair<string, string>> query, string accept, int maximumAnswerBytes,
        CancellationToken cancellationToken) =>
        SendAsync(new(HttpMethod.Get, settings.Address.Resolve(path, query), accept, null, maximumAnswerBytes), cancellationToken);

    /// <summary>
    /// Reads a resource of the host unless the host still has the body that the caller holds.
    /// </summary>
    /// <remarks>
    /// The request names the tag in <c>If-None-Match</c>. A host that still has that body answers 304 without one,
    /// and the caller uses what it holds. The host receives the request with its token either way, so it decides at
    /// every read whether the signed-in person may read the resource.
    /// </remarks>
    /// <param name="path">The absolute path, with escaped segments.</param>
    /// <param name="accept">The media type to ask for.</param>
    /// <param name="heldEntityTag">
    /// The strong entity tag of the body the caller holds, as <see cref="HostAnswer.EntityTag"/> gave it, or
    /// <see langword="null"/> when it holds none.
    /// </param>
    /// <param name="maximumAnswerBytes">The largest body to accept.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The answer, whatever its status. The status is 304 when the host still has the body of the tag.</returns>
    /// <exception cref="ArgumentException"><paramref name="heldEntityTag"/> is not a strong entity tag in its quoted form.</exception>
    /// <exception cref="HostSignInRequiredException">There is no sign-in that the host accepts.</exception>
    /// <exception cref="HostUnavailableException">There is no usable answer.</exception>
    public Task<HostAnswer> ReadAsync(string path, string accept, string? heldEntityTag, int maximumAnswerBytes, CancellationToken cancellationToken)
    {
        EntityTagHeaderValue? held = null;
        if (heldEntityTag is not null && (!EntityTagHeaderValue.TryParse(heldEntityTag, out held) || held.IsWeak))
        {
            throw new ArgumentException("An entity tag is sent back as the strong tag the host gave, in its quoted form.", nameof(heldEntityTag));
        }

        return SendAsync(new(HttpMethod.Get, settings.Address.Resolve(path), accept, null, maximumAnswerBytes, held), cancellationToken);
    }

    /// <summary>
    /// Sends a write to the host as one JSON object and expects JSON back.
    /// </summary>
    /// <param name="method">POST or PUT.</param>
    /// <param name="path">The absolute path, with escaped segments.</param>
    /// <param name="json">The JSON object, as UTF-8.</param>
    /// <param name="maximumAnswerBytes">The largest body to accept.</param>
    /// <param name="cancellationToken">Cancels the write. A write that already left may still be carried out.</param>
    /// <returns>The answer, whatever its status.</returns>
    /// <exception cref="HostSignInRequiredException">There is no sign-in that the host accepts.</exception>
    /// <exception cref="HostUnavailableException">
    /// There is no usable answer. <see cref="HostUnavailableException.RequestMayHaveArrived"/> tells whether the write
    /// may have been carried out.
    /// </exception>
    public Task<HostAnswer> WriteAsync(HttpMethod method, string path, ReadOnlyMemory<byte> json, int maximumAnswerBytes,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(method);
        if (method != HttpMethod.Post && method != HttpMethod.Put)
        {
            throw new ArgumentException("A write is sent with POST or PUT.", nameof(method));
        }

        return SendAsync(new(method, settings.Address.Resolve(path), JsonMediaType, json, maximumAnswerBytes), cancellationToken);
    }

    /// <summary>
    /// Asks the host to issue something with a POST that carries no body, and expects an answer of the media type that
    /// it asks for.
    /// </summary>
    /// <remarks>
    /// The host makes something for every such request, so it is not repeated after a failure, as a write is not. The
    /// one repeat after a 401 is made, because the host carried nothing out for that request.
    /// </remarks>
    /// <param name="path">The absolute path, with escaped segments.</param>
    /// <param name="accept">The media type to ask for.</param>
    /// <param name="maximumAnswerBytes">The largest body to accept.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The answer, whatever its status.</returns>
    /// <exception cref="HostSignInRequiredException">There is no sign-in that the host accepts.</exception>
    /// <exception cref="HostUnavailableException">There is no usable answer.</exception>
    public Task<HostAnswer> PostAsync(string path, string accept, int maximumAnswerBytes, CancellationToken cancellationToken) =>
        SendAsync(new(HttpMethod.Post, settings.Address.Resolve(path), accept, null, maximumAnswerBytes), cancellationToken);

    private const string JsonMediaType = "application/json";

    private async Task<HostAnswer> SendAsync(Exchange exchange, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(exchange.MaximumAnswerBytes);
        using var scope = SignInScope.BeginIfNeeded();
        HostAccess? access = null;

        // Each of the two repeats is allowed once for the whole request, whatever the order they come in. A renewed
        // token gives a read no second repeat for a transient failure, so a request is sent three times at most.
        bool mayRepeat = exchange.Method == HttpMethod.Get;
        bool mayRenew = true;
        while (true)
        {
            access ??= await tokens.CurrentAsync(cancellationToken).ConfigureAwait(false) ?? throw HostSignInRequiredException.For(settings);
            SignInScope.Require(access);
            HostAnswer? answer;
            try
            {
                answer = await SendOnceAsync(exchange, access.Token, cancellationToken).ConfigureAwait(false);
            }
            catch (HostUnavailableException failure) when (mayRepeat && failure.IsTransient)
            {
                answer = null;
            }

            if (answer is null || (mayRepeat && answer.Status is (502 or 503 or 504)))
            {
                // The person can sign out or switch accounts while the first attempt is in flight.
                access = null;
                mayRepeat = false;
                continue;
            }

            if (answer.Status != Unauthorized)
            {
                return answer;
            }

            if (!mayRenew)
            {
                throw HostSignInRequiredException.For(settings);
            }

            // The renewed access comes from the sign-in that sent the request, or there is none.
            mayRenew = false;
            access = await tokens.RenewAsync(access, cancellationToken).ConfigureAwait(false) ?? throw HostSignInRequiredException.For(settings);
        }
    }

    // A single interactive account check uses only the grant just issued, never the saved profile or a renewal.
    internal Task<HostAnswer> ReadOnceAsync(string path, string accessToken, CancellationToken cancellationToken) =>
        SendOnceAsync(new(HttpMethod.Get, settings.Address.Resolve(path), JsonMediaType, null, 4096), accessToken, cancellationToken);

    private async Task<HostAnswer> SendOnceAsync(Exchange exchange, string token, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(exchange.Method, exchange.Target);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new(exchange.Accept));
        request.Headers.UserAgent.Add(HostUserAgent.Value);
        if (exchange.Json is { } json)
        {
            request.Content = new ReadOnlyMemoryContent(json) { Headers = { ContentType = new(JsonMediaType) } };
        }

        if (exchange.Held is { } held)
        {
            request.Headers.IfNoneMatch.Add(held);
        }

        // 401 and 413 settle the request by themselves. A 429 can also state a more precise write outcome.
        return await transport.ExchangeAsync(request, exchange.MaximumAnswerBytes,
            static (response, body) => new HostAnswer((int)response.StatusCode, response.Content.Headers.ContentType?.MediaType, body)
            {
                // The contract gives the time to wait as a number of seconds. A date is not read: it would be measured
                // against the clock of this PC, which the host does not know.
                RetryAfter = response.Headers.RetryAfter?.Delta,
                EntityTag = response.Headers.ETag is { IsWeak: false } tag ? tag.Tag : null
            },
            cancellationToken, omitBody: static status => status is Unauthorized or 413, optionalBodyStatus: 429).ConfigureAwait(false);
    }

    private sealed record Exchange(HttpMethod Method, Uri Target, string Accept, ReadOnlyMemory<byte>? Json, int MaximumAnswerBytes,
        EntityTagHeaderValue? Held = null);
}
